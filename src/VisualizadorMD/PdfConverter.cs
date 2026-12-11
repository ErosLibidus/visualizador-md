using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace VisualizadorMD;

/// <param name="Markdown">Texto Markdown resultante (vacío si el PDF no tiene texto).</param>
/// <param name="Pages">Páginas del PDF.</param>
/// <param name="PagesWithoutText">Páginas sin texto seleccionable (probablemente escaneadas).</param>
/// <param name="Images">Imágenes guardadas junto al .md.</param>
/// <param name="ImagesSkipped">Imágenes en formatos que el navegador no muestra (se omiten).</param>
public sealed record PdfConversionResult(string Markdown, int Pages, int PagesWithoutText, int Images, int ImagesSkipped)
{
    public bool HasText => PagesWithoutText < Pages;
}

/// <summary>
/// Convierte un PDF con texto en Markdown, usando la disposición de la página:
/// títulos por tamaño de letra, listas, negrita/cursiva, enlaces e imágenes.
/// No hace OCR: las páginas escaneadas (solo imagen) quedan marcadas como sin texto.
/// </summary>
public static class PdfConverter
{
    /// <param name="Suffix">Puntuación que va después del enlace (queda fuera de los corchetes).</param>
    private sealed record Token(string Text, bool Bold, bool Italic, string? Link, string Suffix = "");

    private sealed class Block
    {
        public required PdfRectangle Bounds { get; init; }
        public required List<List<Token>> Lines { get; init; }
        public required double FontSize { get; init; }
        public required bool AllBold { get; init; }
        public required string PlainText { get; set; }
        public bool Removed { get; set; }
        /// <summary>0 = no es título; 1 a 4 = nivel de título.</summary>
        public int HeadingLevel { get; set; }
        public bool HasBullets => Lines.Any(IsBulletStart);
    }

    private sealed record PageImage(PdfRectangle Bounds, string RelativePath);
    private sealed record PendingFile(string FullPath, byte[] Bytes);

    private sealed class PageData
    {
        public List<Block> Blocks { get; } = [];
        public List<PageImage> Images { get; } = [];
        public double Height { get; init; }
    }

    // Incluye las viñetas de la fuente Symbol/Wingdings que usa Word (zona privada U+F0xx).
    private const string BulletChars = "•◦▪▫●○■□►▸‣⁃∙·";
    private static readonly Regex BulletRegex = new(@"^([" + BulletChars + @"\-–—*+]|\d{1,3}[.)]|[a-zA-Z][.)])$", RegexOptions.Compiled);
    private static readonly Regex BulletPrefixRegex = new(@"^([" + BulletChars + @"])(\S.*)$", RegexOptions.Compiled);
    private static readonly Regex PageNumberRegex = new(@"^\W*((p[aá]g(ina)?|page)\.?\s*)?\d{1,4}(\s*(de|/|of)\s*\d{1,4})?\W*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static PdfConversionResult Convert(string pdfPath, string mdPath, IProgress<string>? progress = null)
    {
        using var document = PdfDocument.Open(pdfPath, new ParsingOptions { UseLenientParsing = true });

        var imagesFolderName = Path.GetFileNameWithoutExtension(mdPath) + "_imagenes";
        var imagesFolder = Path.Combine(Path.GetDirectoryName(mdPath)!, imagesFolderName);

        var pages = new List<PageData>();
        var sizeWeights = new Dictionary<double, int>();
        var filesToWrite = new List<PendingFile>();
        int pagesWithoutText = 0, images = 0, imagesSkipped = 0;

        // ── 1.ª pasada: bloques de texto en orden de lectura, tamaños de letra e imágenes ──
        foreach (var page in document.GetPages())
        {
            progress?.Report($"Leyendo página {page.Number} de {document.NumberOfPages}…");
            var data = new PageData { Height = page.Height };
            pages.Add(data);

            var letters = page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
            if (letters.Count == 0) pagesWithoutText++;
            foreach (var l in letters)
            {
                var key = RoundSize(l.PointSize);
                sizeWeights[key] = sizeWeights.GetValueOrDefault(key) + 1;
            }

            if (letters.Count > 0)
            {
                var links = SafeHyperlinks(page);
                var bullets = BulletShapes(page);
                var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters);
                var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
                foreach (var tb in UnsupervisedReadingOrderDetector.Instance.Get(blocks))
                {
                    var block = BuildBlock(tb, links, bullets);
                    if (block is not null) data.Blocks.Add(block);
                }
            }

            foreach (var image in SafeImages(page))
            {
                if (image.BoundingBox.Width < 24 || image.BoundingBox.Height < 24) continue;   // íconos y adornos
                var file = ImageFile(image, $"pagina{page.Number}-{data.Images.Count + 1}");
                if (file is null) { imagesSkipped++; continue; }
                images++;
                filesToWrite.Add(new PendingFile(Path.Combine(imagesFolder, file.Value.Name), file.Value.Bytes));
                data.Images.Add(new PageImage(image.BoundingBox, $"{imagesFolderName}/{file.Value.Name}"));
            }
        }

        // Sin texto en ninguna página: no se escribe nada, tampoco las imágenes.
        if (pagesWithoutText == pages.Count)
            return new PdfConversionResult("", pages.Count, pagesWithoutText, 0, 0);

        foreach (var file in filesToWrite)
        {
            Directory.CreateDirectory(imagesFolder);
            File.WriteAllBytes(file.FullPath, file.Bytes);
        }

        progress?.Report("Armando el Markdown…");

        // ── Tamaño del texto normal y niveles de título ──
        var bodySize = sizeWeights.MaxBy(kv => kv.Value).Key;
        var headingSizes = pages.SelectMany(p => p.Blocks)
            .Where(b => b.FontSize >= bodySize * 1.12 && b.Lines.Count <= 3 && b.PlainText.Length <= 200)
            .Select(b => b.FontSize).Distinct().OrderByDescending(s => s).ToList();
        var boldHeadingLevel = Math.Clamp(headingSizes.Count + 1, 2, 4);

        RemoveHeadersAndFooters(pages);
        foreach (var b in pages.SelectMany(p => p.Blocks))
            b.HeadingLevel = HeadingLevel(b, bodySize, headingSizes, boldHeadingLevel);
        foreach (var p in pages) MergeSplitParagraphs(p.Blocks);

        // ── 2.ª pasada: escribir ──
        var sb = new StringBuilder();
        sb.AppendLine($"<!-- Convertido de \"{Path.GetFileName(pdfPath)}\" el {DateTime.Now:dd/MM/yyyy HH:mm}. Revisá títulos, tablas y listas. -->");
        sb.AppendLine();

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            sb.AppendLine($"<!-- Página {i + 1} -->");
            sb.AppendLine();

            var pendingImages = page.Images.OrderByDescending(im => im.Bounds.Top).ToList();
            var visibleBlocks = page.Blocks.Where(b => !b.Removed).ToList();
            if (visibleBlocks.Count == 0 && pendingImages.Count == 0)
            {
                sb.AppendLine("<!-- Página sin texto seleccionable (¿escaneada?) -->");
                sb.AppendLine();
            }

            foreach (var block in visibleBlocks)
            {
                // Las imágenes que están por encima de este bloque van antes.
                while (pendingImages.Count > 0 && pendingImages[0].Bounds.Top >= block.Bounds.Top)
                {
                    WriteImage(sb, pendingImages[0]);
                    pendingImages.RemoveAt(0);
                }
                WriteBlock(sb, block);
            }
            foreach (var image in pendingImages) WriteImage(sb, image);
        }

        var markdown = Regex.Replace(sb.ToString(), @"(\r?\n){3,}", Environment.NewLine + Environment.NewLine).TrimEnd() + Environment.NewLine;
        return new PdfConversionResult(markdown, pages.Count, pagesWithoutText, images, imagesSkipped);
    }

    // ───────────────────────────── Lectura de bloques ─────────────────────────────

    private static Block? BuildBlock(TextBlock tb, IReadOnlyList<(PdfRectangle Bounds, string Uri)> links,
                                     IReadOnlyList<PdfRectangle> bulletShapes)
    {
        var lines = new List<List<Token>>();
        var allLetters = new List<Letter>();

        foreach (var line in tb.TextLines)
        {
            var tokens = new List<Token>();

            // Viñeta dibujada (un puntito o cuadradito a la izquierda de la línea), como las de Chrome/Edge.
            if (HasBulletShape(line.BoundingBox, bulletShapes))
                tokens.Add(new Token("•", false, false, null));

            foreach (var word in line.Words)
            {
                var text = CleanText(word.Text);
                if (text.Length == 0) continue;
                var wordLetters = word.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
                allLetters.AddRange(wordLetters);
                var bold = wordLetters.Count > 0 && wordLetters.Count(IsBold) * 2 > wordLetters.Count;
                var italic = wordLetters.Count > 0 && wordLetters.Count(IsItalic) * 2 > wordLetters.Count;

                var link = FindLink(word.BoundingBox, links, out var linkBounds);
                var suffix = "";
                if (link is not null)
                {
                    // La puntuación final que queda fuera del área del enlace va después de los corchetes.
                    for (var k = wordLetters.Count - 1; k > 0 && text.Length > 1; k--)
                    {
                        var l = wordLetters[k];
                        var cx = (l.BoundingBox.Left + l.BoundingBox.Right) / 2;
                        if (!char.IsPunctuation(text[^1]) || cx <= linkBounds.Right) break;
                        suffix = text[^1] + suffix;
                        text = text[..^1];
                    }
                }
                tokens.Add(new Token(text, bold, italic, link, suffix));
            }
            if (tokens.Count > 0 && !(tokens.Count == 1 && tokens[0].Text == "•")) lines.Add(tokens);
        }

        if (lines.Count == 0 || allLetters.Count == 0) return null;

        var sizes = allLetters.Select(l => RoundSize(l.PointSize)).OrderBy(s => s).ToList();
        return new Block
        {
            Bounds = tb.BoundingBox,
            Lines = lines,
            FontSize = sizes[sizes.Count / 2],
            AllBold = lines.SelectMany(l => l).All(t => t.Bold),
            PlainText = string.Join(" ", lines.Select(l => string.Join(" ", l.Select(t => t.Text)))),
        };
    }

    private static bool IsBold(Letter l)
    {
        var name = l.FontName ?? "";
        return name.Contains("bold", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("black", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("heavy", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("semibold", StringComparison.OrdinalIgnoreCase) ||
               l.FontDetails?.IsBold == true;
    }

    private static bool IsItalic(Letter l)
    {
        var name = l.FontName ?? "";
        return name.Contains("italic", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("oblique", StringComparison.OrdinalIgnoreCase) ||
               l.FontDetails?.IsItalic == true;
    }

    private static double RoundSize(double size) => Math.Round(size * 2, MidpointRounding.AwayFromZero) / 2;

    private static string CleanText(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            switch (c)
            {
                case '\u00AD' or '\0' or '\uFFFD': break;                  // guion blando, nulos, caracteres ilegibles
                case 'ﬀ': sb.Append("ff"); break;
                case 'ﬁ': sb.Append("fi"); break;
                case 'ﬂ': sb.Append("fl"); break;
                case 'ﬃ': sb.Append("ffi"); break;
                case 'ﬄ': sb.Append("ffl"); break;
                case 'ﬅ' or 'ﬆ': sb.Append("st"); break;
                case '\u00A0': sb.Append(' '); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString().Trim();
    }

    private static IReadOnlyList<(PdfRectangle, string)> SafeHyperlinks(Page page)
    {
        try
        {
            return page.GetHyperlinks()
                .Where(h => h.Uri is not null && Regex.IsMatch(h.Uri, @"^(https?|mailto):", RegexOptions.IgnoreCase))
                .Select(h => (h.Bounds, h.Uri!))
                .ToList();
        }
        catch { return []; }
    }

    private static string? FindLink(PdfRectangle word, IReadOnlyList<(PdfRectangle Bounds, string Uri)> links, out PdfRectangle bounds)
    {
        var cx = (word.Left + word.Right) / 2;
        var cy = (word.Bottom + word.Top) / 2;
        foreach (var (b, uri) in links)
        {
            if (cx >= b.Left && cx <= b.Right && cy >= b.Bottom && cy <= b.Top)
            {
                bounds = b;
                return uri;
            }
        }
        bounds = default;
        return null;
    }

    /// <summary>Figuras rellenas chiquitas y casi cuadradas: candidatas a viñetas dibujadas.</summary>
    private static IReadOnlyList<PdfRectangle> BulletShapes(Page page)
    {
        try
        {
            return page.Paths
                .Where(p => p.IsFilled)
                .Select(p => p.GetBoundingRectangle())
                .Where(r => r is { } b && b.Width is > 1.5 and < 8 && b.Height is > 1.5 and < 8 && Math.Abs(b.Width - b.Height) < 2.5)
                .Select(r => r!.Value)
                .ToList();
        }
        catch { return []; }
    }

    private static bool HasBulletShape(PdfRectangle line, IReadOnlyList<PdfRectangle> shapes)
    {
        foreach (var s in shapes)
        {
            var cy = (s.Bottom + s.Top) / 2;
            if (cy >= line.Bottom - 2 && cy <= line.Top + 2 && s.Right <= line.Left + 1 && line.Left - s.Right < 25)
                return true;
        }
        return false;
    }

    // ───────────────────────────── Imágenes ─────────────────────────────

    private static IEnumerable<IPdfImage> SafeImages(Page page)
    {
        try { return page.GetImages().ToList(); }
        catch { return []; }
    }

    /// <summary>La imagen como PNG o JPG (nombre y contenido), o null si está en un formato que el navegador no muestra.</summary>
    private static (string Name, byte[] Bytes)? ImageFile(IPdfImage image, string baseName)
    {
        try
        {
            if (image.TryGetPng(out var png)) return (baseName + ".png", png);

            var raw = image.RawMemory.ToArray();
            if (raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8) return (baseName + ".jpg", raw);
            return null;   // JPEG 2000, JBIG2, etc.
        }
        catch { return null; }
    }

    private static void WriteImage(StringBuilder sb, PageImage image)
    {
        sb.AppendLine($"![Imagen](<{image.RelativePath}>)");
        sb.AppendLine();
    }

    // ───────────────────────────── Encabezados y pies de página ─────────────────────────────

    /// <summary>
    /// Quita encabezados/pies (bloques en el 10 % superior o inferior de la página) que se repiten
    /// en la mayoría de las páginas, y los números de página.
    /// </summary>
    private static void RemoveHeadersAndFooters(List<PageData> pages)
    {
        static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"\d+", "#").Trim();

        var edges = pages
            .Select(p => p.Blocks
                .Where(b => b.Bounds.Bottom >= p.Height * 0.9 || b.Bounds.Top <= p.Height * 0.1)
                .ToArray())
            .ToList();

        var counts = edges.SelectMany(e => e.Select(b => Normalize(b.PlainText)).Distinct())
            .GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        var threshold = Math.Max(2, (int)Math.Ceiling(pages.Count * 0.5));

        foreach (var block in edges.SelectMany(e => e))
        {
            var isPageNumber = block.PlainText.Length <= 20 && PageNumberRegex.IsMatch(block.PlainText);
            var repeats = pages.Count >= 3 && block.PlainText.Length <= 150 && counts[Normalize(block.PlainText)] >= threshold;
            if (isPageNumber || repeats) block.Removed = true;
        }
    }

    // ───────────────────────────── Escritura de bloques ─────────────────────────────

    private static int HeadingLevel(Block block, double bodySize, List<double> headingSizes, int boldHeadingLevel)
    {
        if (block.HasBullets) return 0;

        // Títulos por tamaño de letra (el más grande es #).
        var index = headingSizes.IndexOf(block.FontSize);
        if (index >= 0 && block.Lines.Count <= 3 && block.PlainText.Length <= 200)
            return Math.Min(index + 1, 4);

        // Línea corta, toda en negrita y del tamaño del texto: título menor.
        if (block.AllBold && block.Lines.Count == 1 && block.PlainText.Length <= 90 &&
            !block.PlainText.EndsWith('.') && block.FontSize >= bodySize * 0.95)
            return boldHeadingLevel;

        return 0;
    }

    /// <summary>
    /// Junta párrafos cortados en dos bloques (cambio de columna, salto de línea raro):
    /// el primero no termina en punto y el segundo empieza en minúscula.
    /// </summary>
    private static void MergeSplitParagraphs(List<Block> blocks)
    {
        Block? previous = null;
        foreach (var block in blocks)
        {
            if (block.Removed) continue;
            var isParagraph = block.HeadingLevel == 0 && !block.HasBullets;
            if (previous is not null && isParagraph &&
                !Regex.IsMatch(previous.PlainText, @"[.:;!?…)""»]$") &&
                block.PlainText.Length > 0 && char.IsLower(block.PlainText[0]))
            {
                foreach (var line in block.Lines) previous.Lines.Add(line);
                previous.PlainText += " " + block.PlainText;
                block.Removed = true;
                continue;
            }
            previous = isParagraph ? block : null;
        }
    }

    private static void WriteBlock(StringBuilder sb, Block block)
    {
        if (block.HeadingLevel > 0)
        {
            sb.AppendLine($"{new string('#', block.HeadingLevel)} {EscapeText(block.PlainText)}");
            sb.AppendLine();
            return;
        }

        // Párrafos y listas: cada línea que empieza con viñeta o número abre un elemento nuevo.
        var items = new List<(string? Marker, List<Token> Tokens)>();
        foreach (var line in block.Lines)
        {
            var tokens = new List<Token>(line);
            var marker = ExtractBullet(tokens);
            if (marker is not null || items.Count == 0)
                items.Add((marker, tokens));
            else
                AppendLine(items[^1].Tokens, tokens);
        }

        var isList = items.Any(i => i.Marker is not null);
        foreach (var (marker, tokens) in items)
        {
            var text = RenderTokens(tokens);
            if (marker is null)
            {
                sb.AppendLine(isList ? text : EscapeLineStart(text));
                if (!isList) sb.AppendLine();
            }
            else
            {
                sb.AppendLine($"{marker} {text}");
            }
        }
        sb.AppendLine();
    }

    private static bool IsBulletStart(List<Token> line) =>
        (line.Count > 1 && BulletRegex.IsMatch(line[0].Text)) || BulletPrefixRegex.IsMatch(line[0].Text);

    /// <summary>Si la línea empieza con una viñeta, la quita y devuelve el marcador Markdown.</summary>
    private static string? ExtractBullet(List<Token> tokens)
    {
        var first = tokens[0].Text;

        // Viñeta pegada al texto: "•Texto".
        var glued = BulletPrefixRegex.Match(first);
        if (glued.Success)
        {
            tokens[0] = tokens[0] with { Text = glued.Groups[2].Value };
            return "-";
        }

        if (tokens.Count < 2 || !BulletRegex.IsMatch(first)) return null;
        tokens.RemoveAt(0);
        if (Regex.IsMatch(first, @"^\d+[.)]$")) return first.TrimEnd(')', '.') + ".";
        if (Regex.IsMatch(first, @"^[a-zA-Z][.)]$")) { tokens.Insert(0, new Token(first, false, false, null)); return "-"; }
        return "-";
    }

    /// <summary>Une una línea a la anterior, juntando palabras cortadas con guion al final de línea.</summary>
    private static void AppendLine(List<Token> target, List<Token> line)
    {
        if (target.Count > 0 && line.Count > 0)
        {
            var last = target[^1];
            var next = line[0];
            if (last.Text.Length > 1 && last.Text.EndsWith('-') && next.Text.Length > 0 && char.IsLower(next.Text[0]))
            {
                target[^1] = last with { Text = last.Text[..^1] + next.Text };
                target.AddRange(line.Skip(1));
                return;
            }
        }
        target.AddRange(line);
    }

    /// <summary>Palabras → texto con **negrita**, *cursiva* y [enlaces](url), agrupando palabras seguidas.</summary>
    private static string RenderTokens(List<Token> tokens)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < tokens.Count)
        {
            var t = tokens[i];
            var j = i;
            while (j + 1 < tokens.Count && tokens[j].Suffix.Length == 0 &&
                   tokens[j + 1].Bold == t.Bold && tokens[j + 1].Italic == t.Italic && tokens[j + 1].Link == t.Link) j++;

            var text = string.Join(" ", tokens.Skip(i).Take(j - i + 1).Select(x => EscapeText(x.Text)));
            if (t.Bold && t.Italic) text = $"***{text}***";
            else if (t.Bold) text = $"**{text}**";
            else if (t.Italic) text = $"*{text}*";
            if (t.Link is not null) text = $"[{text}](<{t.Link}>)";
            text += EscapeText(tokens[j].Suffix);

            if (sb.Length > 0) sb.Append(' ');
            sb.Append(text);
            i = j + 1;
        }
        return sb.ToString();
    }

    private static string EscapeText(string s)
    {
        s = s.Replace("\\", "\\\\").Replace("*", "\\*").Replace("`", "\\`")
             .Replace("[", "\\[").Replace("]", "\\]").Replace("<", "\\<");
        return Regex.Replace(s, @"(^_|_$)", "\\_");
    }

    /// <summary>Evita que un párrafo común se lea como título, cita o lista.</summary>
    private static string EscapeLineStart(string s)
    {
        if (Regex.IsMatch(s, @"^(#|>|[-+]\s|=+\s*$)")) return "\\" + s;
        var m = Regex.Match(s, @"^(\d+)([.)])(\s)");
        return m.Success ? $"{m.Groups[1].Value}\\{m.Groups[2].Value}{s[(m.Length - 1)..]}" : s;
    }
}
