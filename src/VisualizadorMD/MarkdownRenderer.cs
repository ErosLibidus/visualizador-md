using System.IO;
using System.Net;
using System.Text;
using Markdig;

namespace VisualizadorMD;

/// <summary>Convierte Markdown en una página HTML completa con estilos claro/oscuro.</summary>
public static class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()      // tablas, listas de tareas, notas al pie, anclas, alertas, etc.
        .UseEmojiAndSmiley()
        .UseYamlFrontMatter()         // oculta el bloque --- yaml --- del principio
        .Build();

    public static readonly string[] Extensions = [".md", ".markdown", ".mdown", ".mkd", ".mkdn", ".mdwn", ".mdx"];

    public static bool IsMarkdown(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Solo el HTML del documento, sin la página (se usa para la vista previa en vivo).</summary>
    public static string RenderBody(string markdown) => Markdown.ToHtml(markdown, Pipeline);

    public static string RenderPage(string markdown, string title)
    {
        var body = RenderBody(markdown);
        return $$"""
            <!DOCTYPE html>
            <html lang="es">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy"
                  content="default-src 'none'; img-src * data:; media-src *; style-src 'self' 'unsafe-inline'; font-src * data:;">
            <title>{{WebUtility.HtmlEncode(title)}}</title>
            <style>{{Css}}</style>
            </head>
            <body>
            <article class="markdown-body">
            {{body}}
            </article>
            </body>
            </html>
            """;
    }

    public static string ReadText(string path) => ReadDocument(path).Text;

    /// <summary>
    /// Lee el archivo tolerando que otro programa lo tenga abierto y detecta la codificación,
    /// que se devuelve para guardar después con la misma (con o sin BOM, UTF-8/UTF-16 o ANSI).
    /// </summary>
    public static (string Text, Encoding Encoding) ReadDocument(string path)
    {
        byte[] bytes;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var ms = new MemoryStream())
        {
            fs.CopyTo(ms);
            bytes = ms.ToArray();
        }

        try
        {
            // UTF-8 estricto (o UTF-16/32 si hay BOM).
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
            var text = reader.ReadToEnd();
            var enc = reader.CurrentEncoding;
            if (enc is UTF8Encoding)
                enc = new UTF8Encoding(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            return (text, enc);
        }
        catch (DecoderFallbackException)
        {
            // Archivos viejos guardados en ANSI (Windows-1252).
            var ansi = Encoding.GetEncoding(1252);
            return (ansi.GetString(bytes), ansi);
        }
    }

    private const string Css = """
        :root { color-scheme: light dark; }
        html, body { margin: 0; padding: 0; }
        body {
          --fg: #1f2328; --muted: #59636e; --bg: #ffffff; --border: #d1d9e0;
          --code-bg: #f6f8fa; --link: #0969da; --quote: #59636e; --row: #f6f8fa;
          --mark: #fff8c5;
          background: var(--bg); color: var(--fg);
          font-family: "Segoe UI", -apple-system, system-ui, sans-serif;
          font-size: 16px; line-height: 1.6;
        }
        @media (prefers-color-scheme: dark) {
          body {
            --fg: #e6edf3; --muted: #9198a1; --bg: #0d1117; --border: #3d444d;
            --code-bg: #151b23; --link: #4493f8; --quote: #9198a1; --row: #151b23;
            --mark: #bb800926;
          }
        }
        .markdown-body { max-width: 900px; margin: 0 auto; padding: 32px 40px 64px; word-wrap: break-word; }
        .markdown-body > *:first-child { margin-top: 0 !important; }
        h1, h2, h3, h4, h5, h6 { margin: 24px 0 16px; font-weight: 600; line-height: 1.25; }
        h1 { font-size: 2em; padding-bottom: .3em; border-bottom: 1px solid var(--border); }
        h2 { font-size: 1.5em; padding-bottom: .3em; border-bottom: 1px solid var(--border); }
        h3 { font-size: 1.25em; } h4 { font-size: 1em; } h5 { font-size: .875em; }
        h6 { font-size: .85em; color: var(--muted); }
        p, blockquote, ul, ol, dl, table, pre, details { margin: 0 0 16px; }
        a { color: var(--link); text-decoration: none; }
        a:hover { text-decoration: underline; }
        img { max-width: 100%; box-sizing: content-box; }
        hr { height: 4px; padding: 0; margin: 24px 0; background: var(--border); border: 0; border-radius: 2px; }
        ul, ol { padding-left: 2em; }
        li + li { margin-top: .25em; }
        li > input[type=checkbox] { margin: 0 .4em .2em -1.4em; vertical-align: middle; }
        ul.contains-task-list { list-style: none; }
        blockquote { padding: 0 1em; color: var(--quote); border-left: .25em solid var(--border); }
        mark { background: var(--mark); color: inherit; }
        code, kbd, pre { font-family: "Cascadia Mono", Consolas, "Courier New", monospace; font-size: 85%; }
        code { padding: .2em .4em; background: var(--code-bg); border-radius: 6px; }
        pre { padding: 16px; overflow: auto; line-height: 1.45; background: var(--code-bg); border-radius: 6px; }
        pre code { padding: 0; background: transparent; font-size: 100%; white-space: pre; }
        kbd { padding: 2px 5px; border: 1px solid var(--border); border-bottom-width: 2px; border-radius: 6px; background: var(--code-bg); }
        table { border-collapse: collapse; display: block; width: max-content; max-width: 100%; overflow: auto; }
        th, td { padding: 6px 13px; border: 1px solid var(--border); }
        th { font-weight: 600; }
        tr:nth-child(2n) { background: var(--row); }
        .footnotes { font-size: .875em; color: var(--muted); }
        .markdown-alert { padding: .5em 1em; margin-bottom: 16px; border-left: .25em solid var(--border); }
        .markdown-alert-title { display: flex; align-items: center; font-weight: 600; margin: 0 0 4px; }
        .markdown-alert-title svg { margin-right: 8px; fill: currentColor; }
        .markdown-alert > :last-child { margin-bottom: 0; }
        .markdown-alert-note { border-color: #0969da; } .markdown-alert-tip { border-color: #1a7f37; }
        .markdown-alert-important { border-color: #8250df; } .markdown-alert-warning { border-color: #9a6700; }
        .markdown-alert-caution { border-color: #cf222e; }
        @media print {
          body { --fg: #000; --bg: #fff; --muted: #444; --border: #bbb; --code-bg: #f3f3f3; --link: #0645ad; --row: #f7f7f7; --quote: #444; }
          .markdown-body { max-width: none; padding: 0; }
          pre, blockquote, table, img { page-break-inside: avoid; }
          h1, h2, h3 { page-break-after: avoid; }
        }
        """;
}
