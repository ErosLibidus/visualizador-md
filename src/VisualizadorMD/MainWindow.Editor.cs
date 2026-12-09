using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Search;

namespace VisualizadorMD;

/// <summary>Cómo se muestra el documento.</summary>
public enum ViewMode
{
    /// <summary>Documento con formato.</summary>
    Preview,
    /// <summary>Texto Markdown original, solo lectura.</summary>
    Source,
    /// <summary>Editor y vista previa en vivo, lado a lado.</summary>
    Edit,
}

// Modos de visualización, edición y guardado.
public partial class MainWindow
{
    private ViewMode _mode = ViewMode.Preview;
    private Encoding _fileEncoding = new UTF8Encoding(false);
    private bool _isDirty;
    private bool _loadingEditor;
    private readonly DispatcherTimer _livePreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private void InitEditor()
    {
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.AllowScrollBelowDocument = true;
        Editor.TextChanged += Editor_TextChanged;
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => QueueScrollSync();
        SearchPanel.Install(Editor);   // Ctrl+F dentro del editor

        _livePreviewTimer.Tick += async (_, _) =>
        {
            _livePreviewTimer.Stop();
            await UpdateLivePreviewAsync();
        };
    }

    // ───────────────────────────── Modos ─────────────────────────────

    private void PreviewMode_Click(object sender, RoutedEventArgs e) => SetMode(ViewMode.Preview);
    private void SourceMode_Click(object sender, RoutedEventArgs e) => SetMode(ViewMode.Source);
    private void EditMode_Click(object sender, RoutedEventArgs e) => SetMode(ViewMode.Edit);
    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void SetMode(ViewMode mode)
    {
        if (_currentFile is null) mode = ViewMode.Preview;
        var previous = _mode;
        _mode = mode;

        var showEditor = mode != ViewMode.Preview;
        var showPreview = mode != ViewMode.Source;
        var both = showEditor && showPreview;

        EditorColumn.Width = showEditor ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SplitterColumn.Width = both ? GridLength.Auto : new GridLength(0);
        PreviewColumn.Width = showPreview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Editor.Visibility = showEditor ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        WebView.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;

        Editor.IsReadOnly = mode != ViewMode.Edit;
        Editor.Options.HighlightCurrentLine = mode == ViewMode.Edit;

        HighlightModeButton(PreviewModeButton, mode == ViewMode.Preview);
        HighlightModeButton(SourceModeButton, mode == ViewMode.Source);
        HighlightModeButton(EditModeButton, mode == ViewMode.Edit);
        UpdateSaveButton();

        if (showEditor)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { Editor.Focus(); Editor.TextArea.Focus(); });

        // Al volver a la vista previa con cambios sin guardar, que muestre el texto actual.
        if (showPreview && _isDirty && previous == ViewMode.Source)
            _ = UpdateLivePreviewAsync();
        QueueScrollSync();
    }

    private void HighlightModeButton(Button button, bool active)
    {
        if (active) button.SetResourceReference(BackgroundProperty, "BarActive");
        else button.ClearValue(BackgroundProperty);
    }

    private void UpdateModeButtons()
    {
        var hasFile = _currentFile is not null;
        PreviewModeButton.IsEnabled = SourceModeButton.IsEnabled = EditModeButton.IsEnabled = hasFile;
        if (!hasFile) SetMode(ViewMode.Preview);
    }

    private void UpdateSaveButton()
    {
        SaveButton.Visibility = _mode == ViewMode.Edit || _isDirty ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = _isDirty;
    }

    // ───────────────────────────── Texto del editor ─────────────────────────────

    /// <summary>Carga el archivo actual en el editor. Con keepPosition conserva cursor y scroll.</summary>
    private void LoadEditorFromDisk(bool keepPosition)
    {
        if (_currentFile is null)
        {
            SetEditorText("", keepPosition: false);
            return;
        }

        var (text, encoding) = MarkdownRenderer.ReadDocument(_currentFile);
        _fileEncoding = encoding;
        SetEditorText(text, keepPosition);
    }

    private void SetEditorText(string text, bool keepPosition)
    {
        var caret = Editor.CaretOffset;
        var scroll = Editor.VerticalOffset;

        _loadingEditor = true;
        try
        {
            Editor.Document.Text = text;
            Editor.Document.UndoStack.ClearAll();
            if (keepPosition)
            {
                Editor.CaretOffset = Math.Min(caret, text.Length);
                Editor.ScrollToVerticalOffset(scroll);
            }
            else
            {
                Editor.CaretOffset = 0;
                Editor.ScrollToHome();
            }
        }
        finally { _loadingEditor = false; }

        SetDirty(false);
    }

    private void Editor_TextChanged(object? sender, EventArgs e)
    {
        if (_loadingEditor) return;
        SetDirty(true);
        _livePreviewTimer.Stop();
        _livePreviewTimer.Start();
    }

    private void SetDirty(bool dirty)
    {
        _isDirty = dirty;
        UpdateTitle();
        UpdateSaveButton();
    }

    private void UpdateTitle()
    {
        Title = _currentFile is null
            ? "Visualizador de Markdown"
            : $"{(_isDirty ? "● " : "")}{Path.GetFileName(_currentFile)} - Visualizador de Markdown";
    }

    /// <summary>
    /// Reemplaza el contenido de la vista previa sin recargar la página: no parpadea y conserva el scroll.
    /// ExecuteScriptAsync funciona aunque los scripts del documento estén desactivados.
    /// </summary>
    private async Task UpdateLivePreviewAsync()
    {
        if (Core is null || _currentFile is null) return;
        var html = MarkdownRenderer.RenderBody(Editor.Text);
        var script = "(() => { const a = document.querySelector('article.markdown-body'); if (!a) return false; " +
                     $"a.innerHTML = {JsonSerializer.Serialize(html)}; return true; }})()";
        try
        {
            if (await Core.ExecuteScriptAsync(script) != "true") await ReloadAsync();
            else QueueScrollSync();
        }
        catch { /* la página se está recargando: la próxima pulsación lo actualiza */ }
    }

    private bool _scrollSyncQueued;

    /// <summary>En modo Editar, la vista previa acompaña al editor (misma posición proporcional).</summary>
    private void QueueScrollSync()
    {
        if (_mode != ViewMode.Edit || _scrollSyncQueued || Core is null) return;
        _scrollSyncQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            _scrollSyncQueued = false;
            var max = Editor.ExtentHeight - Editor.ViewportHeight;
            var ratio = max > 0 ? Math.Clamp(Editor.VerticalOffset / max, 0, 1) : 0;
            var r = ratio.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                await Core.ExecuteScriptAsync(
                    $"window.scrollTo(0, {r} * (document.documentElement.scrollHeight - window.innerHeight))");
            }
            catch { }
        });
    }

    // ───────────────────────────── Guardar y cambios pendientes ─────────────────────────────

    private bool Save()
    {
        if (_currentFile is null || !_isDirty) return true;

        var text = Editor.Text;
        var encoding = _fileEncoding;
        var note = "";
        if (encoding.CodePage == 1252 && encoding.GetString(encoding.GetBytes(text)) != text)
        {
            // Hay caracteres que no existen en ANSI (emojis, otros alfabetos): se pasa a UTF-8 para no perderlos.
            encoding = _fileEncoding = new UTF8Encoding(false);
            note = " (convertido a UTF-8)";
        }

        try
        {
            File.WriteAllText(_currentFile, text, encoding);
        }
        catch (Exception ex)
        {
            ShowError($"No se pudo guardar el archivo:\n{ex.Message}");
            return false;
        }

        SetDirty(false);
        StatusRight.Text = $"Guardado {DateTime.Now:HH:mm:ss}{note}";
        return true;
    }

    /// <summary>
    /// Si hay cambios sin guardar, pregunta qué hacer. Devuelve false si el usuario cancela.
    /// </summary>
    private bool ConfirmLeave()
    {
        if (!_isDirty || _currentFile is null) return true;

        var r = MessageBox.Show(this,
            $"¿Querés guardar los cambios en \"{Path.GetFileName(_currentFile)}\"?",
            "Visualizador de Markdown", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        if (r == MessageBoxResult.Yes) return Save();
        if (r == MessageBoxResult.No)
        {
            SetDirty(false);
            return true;
        }
        return false;
    }

    /// <summary>F5 / Recargar: vuelve a leer el archivo del disco.</summary>
    private async Task ReloadFromDiskAsync()
    {
        if (_currentFile is null) return;
        if (_isDirty)
        {
            var r = MessageBox.Show(this,
                "Hay cambios sin guardar. ¿Descartarlos y recargar el archivo del disco?",
                "Visualizador de Markdown", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
        }
        LoadEditorFromDisk(keepPosition: true);
        await ReloadAsync();
    }

    /// <summary>El archivo cambió en disco (otro programa, o nuestro propio guardado).</summary>
    private async Task OnDiskChangedAsync()
    {
        if (_currentFile is null) return;
        if (!File.Exists(_currentFile))
        {
            StatusRight.Text = "El archivo ya no existe en disco";
            return;
        }

        string diskText;
        try { diskText = MarkdownRenderer.ReadText(_currentFile); }
        catch { return; }   // otro programa lo está escribiendo: llegará otro aviso

        if (diskText == Editor.Text)
        {
            if (_isDirty) SetDirty(false);
            return;          // nuestro propio guardado: no hay nada que recargar
        }

        if (_isDirty)
        {
            var r = MessageBox.Show(this,
                $"\"{Path.GetFileName(_currentFile)}\" cambió en disco y vos tenés cambios sin guardar.\n\n" +
                "¿Recargar el archivo del disco y descartar tus cambios?",
                "Visualizador de Markdown", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes)
            {
                StatusRight.Text = "El archivo cambió en disco (se mantienen tus cambios)";
                return;
            }
        }

        LoadEditorFromDisk(keepPosition: true);
        await ReloadAsync();
        StatusRight.Text = $"Actualizado {DateTime.Now:HH:mm:ss}";
    }

    // ───────────────────────────── Tema del editor ─────────────────────────────

    private void ApplyEditorTheme(bool dark)
    {
        Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        Editor.Background = B(dark ? "#0D1117" : "#FFFFFF");
        Editor.Foreground = B(dark ? "#E6EDF3" : "#1F2328");
        Editor.LineNumbersForeground = B(dark ? "#6E7681" : "#8C959F");
        Editor.TextArea.SelectionBrush = B(dark ? "#664493F8" : "#550969DA");
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.SelectionBorder = null;
        Editor.TextArea.Caret.CaretBrush = Editor.Foreground;
        Editor.TextArea.TextView.CurrentLineBackground = B(dark ? "#161B22" : "#F6F8FA");
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        // Un problema con el resaltado no debe impedir que la ventana cargue: en ese caso, texto plano.
        try { Editor.SyntaxHighlighting = MarkdownHighlighting.Get(dark); }
        catch { Editor.SyntaxHighlighting = null; }
    }
}
