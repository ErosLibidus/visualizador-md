using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using UglyToad.PdfPig.Exceptions;

namespace VisualizadorMD;

// Abrir un PDF lo convierte en Markdown y abre el resultado en modo Editar para revisarlo.
public partial class MainWindow
{
    private bool _converting;
    private bool _openNextInEditMode;
    private string? _pendingStatus;

    public static bool IsPdf(string path) =>
        string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    private async Task ConvertPdfAsync(string pdfPath)
    {
        if (_converting) return;
        if (!ConfirmLeave()) return;

        var dlg = new SaveFileDialog
        {
            Title = "Convertir PDF a Markdown: ¿dónde guardo el .md?",
            Filter = "Markdown (*.md)|*.md",
            FileName = Path.GetFileNameWithoutExtension(pdfPath) + ".md",
            InitialDirectory = Path.GetDirectoryName(pdfPath),
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        var mdPath = dlg.FileName;

        _converting = true;
        Mouse.OverrideCursor = Cursors.Wait;
        StatusRight.Text = "Convirtiendo PDF…";
        var progress = new Progress<string>(s => StatusRight.Text = s);

        PdfConversionResult result;
        try
        {
            result = await Task.Run(() => PdfConverter.Convert(pdfPath, mdPath, progress));
        }
        catch (PdfDocumentEncryptedException)
        {
            StatusRight.Text = "";
            ShowError("El PDF está protegido con contraseña y no se puede convertir.");
            return;
        }
        catch (Exception ex)
        {
            StatusRight.Text = "";
            ShowError($"No se pudo convertir el PDF:\n{ex.Message}");
            return;
        }
        finally
        {
            _converting = false;
            Mouse.OverrideCursor = null;
        }

        if (!result.HasText)
        {
            StatusRight.Text = "";
            ShowError("Este PDF no tiene texto seleccionable: parece un documento escaneado (solo imágenes).\n\n" +
                      "Para convertirlo haría falta reconocimiento de texto (OCR), que el visualizador todavía no incluye.");
            return;
        }

        try
        {
            File.WriteAllText(mdPath, result.Markdown, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            StatusRight.Text = "";
            ShowError($"No se pudo guardar el Markdown:\n{ex.Message}");
            return;
        }

        var summary = $"PDF convertido: {result.Pages} página(s)";
        if (result.Images > 0) summary += $", {result.Images} imagen(es)";
        if (result.PagesWithoutText > 0) summary += $" · {result.PagesWithoutText} página(s) sin texto (¿escaneadas?)";
        if (result.ImagesSkipped > 0) summary += $" · {result.ImagesSkipped} imagen(es) en formato no compatible";
        _pendingStatus = summary;

        if (string.Equals(Path.GetFullPath(mdPath), _currentFile, StringComparison.OrdinalIgnoreCase))
        {
            // Se sobrescribió el documento abierto: recargar y pasar a Editar.
            LoadEditorFromDisk(keepPosition: false);
            await ReloadAsync();
            SetMode(ViewMode.Edit);
            StatusRight.Text = summary;
            _pendingStatus = null;
            return;
        }

        _openNextInEditMode = true;
        OpenFile(mdPath);
    }

    /// <summary>Se llama al terminar de abrir un documento nuevo.</summary>
    private void AfterDocumentOpened()
    {
        if (_pendingStatus is not null)
        {
            StatusRight.Text = _pendingStatus;
            _pendingStatus = null;
        }
        if (_openNextInEditMode && _currentFile is not null)
        {
            _openNextInEditMode = false;
            SetMode(ViewMode.Edit);
        }
    }
}
