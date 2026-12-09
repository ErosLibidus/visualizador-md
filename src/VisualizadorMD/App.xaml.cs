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

        // "VisualizadorMD.exe archivo.md" (también lo usa "Abrir con..." del Explorador).
        var file = e.Args.FirstOrDefault(a => !a.StartsWith('-'));
        var window = new MainWindow(file);
        MainWindow = window;
        window.Show();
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
