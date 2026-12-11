# Visualizador de Markdown para Windows

Una app de escritorio (WPF, .NET 10) que muestra archivos `.md` con formato. Funciona en **Windows 10 y Windows 11** (64 bits).

## Instalar

1. Descargá el `.msi` del [último release](https://github.com/ErosLibidus/visualizador-md/releases/latest).
2. Hacé doble clic y aceptá el permiso de administrador.

El instalador:

- Copia la app en `C:\Program Files\Visualizador de Markdown\`. No hace falta tener .NET instalado.
- Crea un acceso directo en el menú Inicio.
- Agrega la app a **Abrir con** para los `.md`. Para dejarla como predeterminada: clic derecho en un `.md` → **Abrir con** → **Elegir otra aplicación** → *Visualizador de Markdown* → **Siempre**.

Se desinstala desde **Configuración → Aplicaciones**. Una versión nueva del `.msi` reemplaza a la anterior.

> Requisito: [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Windows 11 ya lo trae, y en Windows 10 llega con Windows Update. Si falta, la app lo avisa y ofrece abrir la descarga.

## Funciones

- Markdown de GitHub vía [Markdig](https://github.com/xoofx/markdig): tablas, listas de tareas, notas al pie, alertas (`> [!NOTE]`), emojis, front matter YAML (oculto) y HTML embebido.
- Muestra imágenes y enlaces relativos, incluidos `../`. Los enlaces a otros `.md` se abren en el visor, con Atrás y Adelante.
- Tres modos de visualización:
  - **Vista previa** (<kbd>Ctrl</kbd>+<kbd>1</kbd>): el documento con formato.
  - **Original** (<kbd>Ctrl</kbd>+<kbd>2</kbd>): el texto Markdown, solo lectura, con resaltado de sintaxis y números de línea.
  - **Editar** (<kbd>Ctrl</kbd>+<kbd>3</kbd> o <kbd>Ctrl</kbd>+<kbd>E</kbd>): editor y vista previa lado a lado. La vista previa se actualiza mientras escribís y acompaña el desplazamiento del editor.
- **Convierte PDF a Markdown**: al abrir o arrastrar un `.pdf`, la app pregunta dónde guardar el `.md` y lo abre en modo Editar para revisarlo. Conserva títulos (según el tamaño de letra), listas, negrita, cursiva, enlaces e imágenes (en una carpeta `<nombre>_imagenes`). Quita encabezados y pies de página repetidos y los números de página, y respeta el orden de lectura en columnas. Las tablas quedan como texto y los PDF escaneados (sin texto) no se pueden convertir porque no hay reconocimiento de texto (OCR). También funciona sin ventana, útil para convertir muchos archivos: `VisualizadorMD.exe --pdf-a-md archivo.pdf [salida.md]`.
- Guardar con <kbd>Ctrl</kbd>+<kbd>S</kbd>, conservando la codificación original del archivo. Un ● en el título marca los cambios sin guardar, y la app pregunta antes de cerrar o abrir otro documento.
- **Se recarga sola** cuando el archivo cambia en disco y conserva la posición de desplazamiento. Si tenés cambios sin guardar, pregunta antes de descartarlos.
- Tema claro, oscuro o el de Windows (<kbd>Ctrl</kbd>+<kbd>T</kbd>), con barra de título oscura incluida.
- Imprimir (<kbd>Ctrl</kbd>+<kbd>P</kbd>) y exportar a PDF (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd>).
- Buscar (<kbd>Ctrl</kbd>+<kbd>F</kbd>), zoom (<kbd>Ctrl</kbd> + rueda), arrastrar y soltar, y abrir desde la línea de comandos.
- Seguridad: los `<script>` que traiga un `.md` no se ejecutan. Los enlaces web se abren en el navegador predeterminado.

## Arquitectura

Diagramas de componentes, flujo de apertura y release: **[docs/arquitectura.md](docs/arquitectura.md)**.

```
visualizador-md/
├─ src/VisualizadorMD/       App WPF
│  ├─ MainWindow.xaml(.cs)   Ventana, WebView2, navegación, recarga, temas, PDF
│  ├─ MainWindow.Editor.cs   Modos Vista previa / Original / Editar, guardado
│  ├─ MainWindow.Pdf.cs      Abrir un PDF → convertir → abrir el .md en Editar
│  ├─ PdfConverter.cs        Conversión PDF → Markdown (PdfPig)
│  ├─ MarkdownHighlighting.cs Resaltado de sintaxis del editor (AvalonEdit)
│  ├─ MarkdownRenderer.cs    Markdown → HTML (Markdig) + CSS
│  ├─ LocalFileHost.cs       Ruta de disco ↔ https://visor.local/…
│  └─ AppSettings.cs         Preferencias en %LOCALAPPDATA%\VisualizadorMD
├─ installer/                Instalador MSI (WiX Toolset 5)
├─ build/                    build-msi.ps1 y make-icon.ps1
├─ docs/                     Diagramas
├─ ejemplos/                 Documentos de prueba
└─ .github/workflows/        Release automático del MSI
```

## Ideas para seguir

- Resaltado de sintaxis en bloques de código (por ejemplo, ColorCode.Core en el servidor, sin JavaScript).
- Panel lateral con el índice de títulos.
- Diagramas Mermaid, que requieren habilitar scripts de forma controlada.
- Instalador para ARM64.

## Licencia

[GNU General Public License v3.0](LICENSE).

Componentes de terceros: [Markdig](https://github.com/xoofx/markdig) (BSD-2-Clause), [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT), [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0) y [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) (licencia de Microsoft).
