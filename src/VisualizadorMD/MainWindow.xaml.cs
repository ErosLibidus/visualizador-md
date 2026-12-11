using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace VisualizadorMD;

public partial class MainWindow : Window
{
    private const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly DispatcherTimer _reloadTimer;
    private string? _pendingFile;
    private string? _currentFile;
    private FileSystemWatcher? _watcher;
    private double? _pendingScroll;

    private CoreWebView2? Core => WebView.CoreWebView2;

    public MainWindow(string? file)
    {
        InitializeComponent();
        _pendingFile = file;

        Width = _settings.Width;
        Height = _settings.Height;
        if (_settings.Maximized) WindowState = WindowState.Maximized;

        // Espera a que el otro programa termine de guardar antes de recargar.
        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reloadTimer.Tick += async (_, _) =>
        {
            _reloadTimer.Stop();
            await OnDiskChangedAsync();
        };

        InitEditor();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // ───────────────────────────── Inicialización ─────────────────────────────

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyTheme();

        try
        {
            // Datos de WebView2 en %LOCALAPPDATA% (la carpeta del .exe puede no tener permisos de escritura).
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppSettings.Folder, "WebView2"));
            await WebView.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            var r = MessageBox.Show(
                "Falta el componente Microsoft Edge WebView2 Runtime, necesario para mostrar los documentos.\n\n" +
                "¿Querés abrir la página de descarga de Microsoft?",
                "Visualizador de Markdown", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes) OpenExternal(WebView2DownloadUrl);
            Close();
            return;
        }

        var core = Core!;
        var s = core.Settings;
        s.IsScriptEnabled = false;            // los .md pueden traer <script>: no se ejecutan
        s.IsWebMessageEnabled = false;
        s.AreDefaultScriptDialogsEnabled = false;
        s.IsStatusBarEnabled = true;          // muestra el destino al pasar sobre un enlace
        s.IsZoomControlEnabled = true;        // Ctrl + rueda
#if !DEBUG
        s.AreDevToolsEnabled = false;
#endif

        core.AddWebResourceRequestedFilter(LocalFileHost.Filter, CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += Core_WebResourceRequested;
        core.NavigationStarting += Core_NavigationStarting;
        core.NavigationCompleted += Core_NavigationCompleted;
        core.NewWindowRequested += Core_NewWindowRequested;
        core.HistoryChanged += (_, _) => UpdateNavButtons();

        ApplyTheme();

        if (_pendingFile is not null) OpenFile(_pendingFile);
        else ShowWelcome();
        _pendingFile = null;
    }

    private void ShowWelcome()
    {
        const string md = """
            # Visualizador de Markdown

            Abrí un archivo **.md** para verlo con formato.

            - Botón **Abrir** o <kbd>Ctrl</kbd>+<kbd>O</kbd>
            - Arrastrá un archivo sobre esta ventana
            - Desde el Explorador: clic derecho → **Abrir con** → *Visualizador de Markdown*

            El documento se actualiza solo cuando el archivo cambia en disco.

            **¿Tenés un PDF?** Abrilo o arrastralo acá: se convierte a Markdown (títulos, listas,
            negritas, enlaces e imágenes) y se abre en modo **Editar** para que lo revises.

            Con un archivo abierto, elegí cómo verlo en la barra:
            **Vista previa** (con formato), **Original** (el texto Markdown, solo lectura)
            o **Editar** (editor y vista previa en vivo, lado a lado).

            | Atajo | Acción |
            |---|---|
            | <kbd>Ctrl</kbd>+<kbd>1</kbd> / <kbd>2</kbd> / <kbd>3</kbd> | Vista previa / Original / Editar |
            | <kbd>Ctrl</kbd>+<kbd>E</kbd> | Entrar o salir de la edición |
            | <kbd>Ctrl</kbd>+<kbd>S</kbd> | Guardar |
            | <kbd>F5</kbd> | Recargar desde el disco |
            | <kbd>Ctrl</kbd>+<kbd>F</kbd> | Buscar en el documento |
            | <kbd>Ctrl</kbd>+<kbd>P</kbd> | Imprimir |
            | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd> | Exportar a PDF |
            | <kbd>Ctrl</kbd>+<kbd>T</kbd> | Cambiar tema |
            | <kbd>Ctrl</kbd> + rueda / <kbd>Ctrl</kbd>+<kbd>0</kbd> | Zoom / restablecer zoom |
            | <kbd>Alt</kbd>+<kbd>←</kbd> / <kbd>Alt</kbd>+<kbd>→</kbd> | Atrás / adelante |
            """;
        Core?.NavigateToString(MarkdownRenderer.RenderPage(md, "Inicio"));
    }

    // ───────────────────────────── Abrir documentos ─────────────────────────────

    public void OpenFile(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch { ShowError($"Ruta inválida: {path}"); return; }

        if (!File.Exists(full)) { ShowError($"No se encontró el archivo:\n{full}"); return; }
        if (Core is null) { _pendingFile = full; return; }

        if (IsPdf(full))
        {
            _ = ConvertPdfAsync(full);
            return;
        }

        if (string.Equals(full, _currentFile, StringComparison.OrdinalIgnoreCase))
        {
            _ = ReloadFromDiskAsync();
            return;
        }
        if (!ConfirmLeave()) return;
        Core.Navigate(LocalFileHost.ToUrl(full));
    }

    private void SetCurrentFile(string? file)
    {
        if (string.Equals(file, _currentFile, StringComparison.OrdinalIgnoreCase)) return;
        _currentFile = file;

        _watcher?.Dispose();
        _watcher = null;

        var hasFile = file is not null;
        ReloadButton.IsEnabled = PrintButton.IsEnabled = PdfButton.IsEnabled = FolderButton.IsEnabled = hasFile;
        StatusText.Text = file ?? "Listo";
        StatusRight.Text = "";

        try { LoadEditorFromDisk(keepPosition: false); }
        catch (Exception ex) { SetEditorText("", false); StatusRight.Text = "No se pudo leer: " + ex.Message; }
        UpdateTitle();
        UpdateModeButtons();
        AfterDocumentOpened();

        if (file is null) return;
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(file)!, Path.GetFileName(file))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            };
            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.Renamed += OnFileChanged;   // muchos editores guardan en un temporal y renombran
            _watcher.EnableRaisingEvents = true;
        }
        catch { /* p. ej. carpetas de red sin notificaciones: sigue funcionando con F5 */ }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e) =>
        Dispatcher.BeginInvoke(() => { _reloadTimer.Stop(); _reloadTimer.Start(); });

    private async Task ReloadAsync()
    {
        if (Core is null || _currentFile is null) return;
        try
        {
            var y = await Core.ExecuteScriptAsync("window.scrollY");
            if (double.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) _pendingScroll = v;
        }
        catch { }
        Core.Reload();
    }

    // ───────────────────────────── WebView2 ─────────────────────────────

    /// <summary>Sirve los .md (convertidos a HTML) y sus recursos (imágenes, etc.) desde el disco.</summary>
    private void Core_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = Core!.Environment;
        var path = LocalFileHost.ToPath(e.Request.Uri);

        try
        {
            if (path is null || !File.Exists(path))
            {
                e.Response = HtmlResponse(env, 404, "Not Found",
                    MarkdownRenderer.RenderPage($"# No encontrado\n\nNo existe el archivo:\n\n`{path ?? e.Request.Uri}`", "No encontrado"));
            }
            else if (MarkdownRenderer.IsMarkdown(path))
            {
                // Con cambios sin guardar se muestra lo que hay en el editor, no lo del disco.
                var md = _isDirty && string.Equals(path, _currentFile, StringComparison.OrdinalIgnoreCase)
                    ? Editor.Text
                    : MarkdownRenderer.ReadText(path);
                e.Response = HtmlResponse(env, 200, "OK", MarkdownRenderer.RenderPage(md, Path.GetFileName(path)));
            }
            else
            {
                var bytes = File.ReadAllBytes(path);
                e.Response = env.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                    $"Content-Type: {LocalFileHost.MimeType(path)}\r\nCache-Control: no-store");
            }
        }
        catch (Exception ex)
        {
            e.Response = HtmlResponse(env, 500, "Error",
                MarkdownRenderer.RenderPage($"# No se pudo abrir el archivo\n\n```\n{ex.Message}\n```", "Error"));
        }
    }

    private static CoreWebView2WebResourceResponse HtmlResponse(CoreWebView2Environment env, int status, string reason, string html) =>
        env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), status, reason,
            "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri;
        if (uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return;

        // Documentos propios: los .md se muestran acá; otros archivos se abren con su programa.
        var local = LocalFileHost.ToPath(uri);
        if (local is not null)
        {
            if (MarkdownRenderer.IsMarkdown(local))
            {
                // Ir a otro documento con cambios sin guardar: preguntar antes (fuera del evento).
                if (_isDirty && !string.Equals(local, _currentFile, StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    Dispatcher.BeginInvoke(() => { if (ConfirmLeave()) Core?.Navigate(uri); });
                }
                return;
            }
            e.Cancel = true;
            if (File.Exists(local) || Directory.Exists(local)) OpenExternal(local);
            else StatusRight.Text = "No existe: " + local;
            return;
        }

        e.Cancel = true;

        // Archivo soltado sobre el documento.
        if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.IsFile)
        {
            if (MarkdownRenderer.IsMarkdown(u.LocalPath) || IsPdf(u.LocalPath)) OpenFile(u.LocalPath);
            else StatusRight.Text = "Solo se pueden abrir archivos Markdown o PDF";
            return;
        }

        // Enlaces web y de correo: navegador / cliente predeterminado.
        if (u is not null && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeMailto))
            OpenExternal(uri);
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // Enlaces con target="_blank": misma lógica que una navegación normal.
        e.Handled = true;
        var local = LocalFileHost.ToPath(e.Uri);
        if (local is not null && MarkdownRenderer.IsMarkdown(local)) Core?.Navigate(e.Uri);
        else if (local is not null) OpenExternal(local);
        else if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            OpenExternal(e.Uri);
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        var local = LocalFileHost.ToPath(Core!.Source);
        SetCurrentFile(local is not null && MarkdownRenderer.IsMarkdown(local) && File.Exists(local) ? local : null);

        if (_pendingScroll is double y)
        {
            _pendingScroll = null;
            try { await Core.ExecuteScriptAsync($"window.scrollTo(0, {y.ToString(CultureInfo.InvariantCulture)})"); }
            catch { }
        }
        UpdateNavButtons();
    }

    private void UpdateNavButtons()
    {
        BackButton.IsEnabled = Core?.CanGoBack == true;
        ForwardButton.IsEnabled = Core?.CanGoForward == true;
    }

    // ───────────────────────────── Comandos ─────────────────────────────

    private void Open_Click(object sender, RoutedEventArgs e) => ShowOpenDialog();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadFromDiskAsync();
    private void Back_Click(object sender, RoutedEventArgs e) { if (Core?.CanGoBack == true) Core.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (Core?.CanGoForward == true) Core.GoForward(); }
    private void Print_Click(object sender, RoutedEventArgs e) => Print();
    private void Pdf_Click(object sender, RoutedEventArgs e) => ExportPdf();
    private void Theme_Click(object sender, RoutedEventArgs e) => CycleTheme();

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFile is not null)
            Process.Start("explorer.exe", $"/select,\"{_currentFile}\"");
    }

    private void ShowOpenDialog()
    {
        var exts = string.Join(";", MarkdownRenderer.Extensions.Select(x => "*" + x));
        var dlg = new OpenFileDialog
        {
            Title = "Abrir Markdown, o un PDF para convertirlo a Markdown",
            Filter = $"Markdown y PDF ({exts};*.pdf)|{exts};*.pdf|Markdown ({exts})|{exts}|PDF para convertir (*.pdf)|*.pdf|Todos los archivos (*.*)|*.*",
            InitialDirectory = _currentFile is null ? null : Path.GetDirectoryName(_currentFile),
        };
        if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
    }

    private void Print()
    {
        if (Core is null || _currentFile is null) return;
        // En modo Original la vista previa está oculta: se usa el diálogo de impresión de Windows.
        Core.ShowPrintUI(WebView.IsVisible ? CoreWebView2PrintDialogKind.Browser : CoreWebView2PrintDialogKind.System);
    }

    private async void ExportPdf()
    {
        if (Core is null || _currentFile is null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Exportar a PDF",
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = Path.GetFileNameWithoutExtension(_currentFile) + ".pdf",
            InitialDirectory = Path.GetDirectoryName(_currentFile),
        };
        if (dlg.ShowDialog(this) != true) return;

        var ps = Core.Environment.CreatePrintSettings();
        ps.ShouldPrintBackgrounds = true;
        ps.ShouldPrintHeaderAndFooter = false;
        StatusRight.Text = "Exportando PDF…";
        var ok = await Core.PrintToPdfAsync(dlg.FileName, ps);
        StatusRight.Text = ok ? "PDF guardado: " + Path.GetFileName(dlg.FileName) : "No se pudo exportar el PDF";
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var ctrl = mods.HasFlag(ModifierKeys.Control);
        var shift = mods.HasFlag(ModifierKeys.Shift);

        switch (e.Key)
        {
            case Key.O when ctrl: e.Handled = true; ShowOpenDialog(); break;
            case Key.F5:
            case Key.R when ctrl: e.Handled = true; await ReloadFromDiskAsync(); break;
            case Key.P when ctrl && !shift: e.Handled = true; Print(); break;
            case Key.S when ctrl && shift: e.Handled = true; ExportPdf(); break;
            case Key.S when ctrl: e.Handled = true; Save(); break;
            case Key.T when ctrl: e.Handled = true; CycleTheme(); break;
            case Key.E when ctrl: e.Handled = true; SetMode(_mode == ViewMode.Edit ? ViewMode.Preview : ViewMode.Edit); break;
            case Key.D1 or Key.NumPad1 when ctrl: e.Handled = true; SetMode(ViewMode.Preview); break;
            case Key.D2 or Key.NumPad2 when ctrl: e.Handled = true; SetMode(ViewMode.Source); break;
            case Key.D3 or Key.NumPad3 when ctrl: e.Handled = true; SetMode(ViewMode.Edit); break;
        }
    }

    // ───────────────────────────── Arrastrar y soltar ─────────────────────────────
    // Solo se interceptan archivos: arrastrar texto dentro del editor sigue funcionando.

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = GetDroppedMarkdown(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        if (GetDroppedMarkdown(e) is { } file) OpenFile(file);
    }

    private static string? GetDroppedMarkdown(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(f => MarkdownRenderer.IsMarkdown(f) || IsPdf(f))
            : null;

    // ───────────────────────────── Tema ─────────────────────────────

    private void CycleTheme()
    {
        _settings.Theme = _settings.Theme switch
        {
            AppTheme.Sistema => AppTheme.Claro,
            AppTheme.Claro => AppTheme.Oscuro,
            _ => AppTheme.Sistema,
        };
        _settings.Save();
        ApplyTheme();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.Theme == AppTheme.Sistema) Dispatcher.BeginInvoke(ApplyTheme);
    }

    private void ApplyTheme()
    {
        var dark = _settings.Theme switch
        {
            AppTheme.Claro => false,
            AppTheme.Oscuro => true,
            _ => SystemUsesDarkTheme(),
        };

        ThemeButton.Content = $"Tema: {_settings.Theme}";

        SetBrush("BarBackground", dark ? "#202020" : "#F3F3F3");
        SetBrush("BarForeground", dark ? "#F0F0F0" : "#1F1F1F");
        SetBrush("BarHover", dark ? "#3A3A3A" : "#E0E0E0");
        SetBrush("BarBorder", dark ? "#333333" : "#DDDDDD");
        SetBrush("BarMuted", dark ? "#A0A0A0" : "#666666");
        SetBrush("BarActive", dark ? "#1F3A5F" : "#D6E4FA");
        SetDarkTitleBar(dark);
        ApplyEditorTheme(dark);

        // Evita el destello blanco al cargar en modo oscuro.
        WebView.DefaultBackgroundColor = dark
            ? System.Drawing.Color.FromArgb(13, 17, 23)
            : System.Drawing.Color.White;

        if (Core is not null)
            Core.Profile.PreferredColorScheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
    }

    private void SetBrush(string key, string hex) =>
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private static bool SystemUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Barra de título oscura (Windows 10 20H1+ y Windows 11; en versiones anteriores no hace nada).</summary>
    private void SetDarkTitleBar(bool dark)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var value = dark ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, 19, ref value, sizeof(int)); // builds anteriores de Windows 10
    }

    // ───────────────────────────── Utilidades ─────────────────────────────

    private static void OpenExternal(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "No se pudo abrir", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, "Visualizador de Markdown", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!ConfirmLeave())
        {
            e.Cancel = true;
            return;
        }

        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _watcher?.Dispose();

        _settings.Maximized = WindowState == WindowState.Maximized;
        var bounds = _settings.Maximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            _settings.Width = bounds.Width;
            _settings.Height = bounds.Height;
        }
        _settings.Save();
    }
}
