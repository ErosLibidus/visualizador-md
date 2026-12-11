using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace VisualizadorMD;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Habilita Windows-1252 y otras páginas de código para archivos que no están en UTF-8.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        DispatcherUnhandledException += OnUnhandledException;

        // Conversión sin ventana: VisualizadorMD.exe --pdf-a-md entrada.pdf [salida.md]
        // Código de salida: 0 = ok, 1 = error, 2 = el PDF no tiene texto (escaneado).
        if (e.Args.Length >= 2 && e.Args[0].Equals("--pdf-a-md", StringComparison.OrdinalIgnoreCase))
        {
            Shutdown(ConvertFromCommandLine(e.Args[1], e.Args.Length >= 3 ? e.Args[2] : null));
            return;
        }

        // "VisualizadorMD.exe archivo.md" (también lo usa "Abrir con..." del Explorador).
        var file = e.Args.FirstOrDefault(a => !a.StartsWith('-'));
        var window = new MainWindow(file);
        MainWindow = window;
        window.Show();
    }

    private static int ConvertFromCommandLine(string pdf, string? md)
    {
        try
        {
            pdf = Path.GetFullPath(pdf);
            md = Path.GetFullPath(md ?? Path.ChangeExtension(pdf, ".md"));
            var result = PdfConverter.Convert(pdf, md);
            if (!result.HasText) return 2;
            File.WriteAllText(md, result.Markdown, new UTF8Encoding(false));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                File.AppendAllText(Path.Combine(AppSettings.Folder, "errores.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] --pdf-a-md {pdf}: {ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch { }
            return 1;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            // Registro para diagnosticar problemas en otras PCs: %LOCALAPPDATA%\VisualizadorMD\errores.log
            Directory.CreateDirectory(AppSettings.Folder);
            File.AppendAllText(Path.Combine(AppSettings.Folder, "errores.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }

        MessageBox.Show(e.Exception.Message, "Visualizador de Markdown - Error",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
