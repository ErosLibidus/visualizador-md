# Arquitectura del Visualizador de Markdown

## 1. Componentes

La app es una ventana WPF que aloja un WebView2 (motor de Edge). La app no levanta ningún servidor web.
Las páginas se piden a un host ficticio `https://visor.local/…`, y la app las atiende en memoria
con el evento `WebResourceRequested`.

```mermaid
flowchart LR
    subgraph Windows["Windows 10 / 11"]
        Disco[("Archivos en disco<br/>.md, imágenes")]
        subgraph App["VisualizadorMD.exe (.NET 10, WPF)"]
            Ventana["MainWindow<br/>barra, atajos, temas"]
            Host["LocalFileHost<br/>ruta ↔ https://visor.local/…"]
            Render["MarkdownRenderer<br/>Markdig + CSS"]
            Watcher["FileSystemWatcher<br/>recarga automática"]
            Ajustes["AppSettings<br/>settings.json"]
            WV["WebView2<br/>(motor Edge, scripts desactivados)"]
        end
        Navegador["Navegador predeterminado"]
    end

    Ventana --> WV
    WV -- "pide https://visor.local/…" --> Ventana
    Ventana --> Host
    Ventana --> Render
    Render -- lee --> Disco
    Watcher -- vigila --> Disco
    Watcher -- "cambió → recargar" --> Ventana
    Ventana --> Ajustes
    WV -- "enlaces http/https" --> Navegador
```

| Pieza | Archivo | Responsabilidad |
|---|---|---|
| Ventana | `src/VisualizadorMD/MainWindow.xaml(.cs)` | UI, comandos, intercepta navegación y pedidos de WebView2, tema y PDF. |
| Host local | `src/VisualizadorMD/LocalFileHost.cs` | `C:\docs\a.md` ↔ `https://visor.local/C:/docs/a.md`, tipos MIME. |
| Renderizador | `src/VisualizadorMD/MarkdownRenderer.cs` | Markdown → HTML (Markdig), CSS claro/oscuro/impresión, codificación. |
| Ajustes | `src/VisualizadorMD/AppSettings.cs` | Tema y tamaño de ventana en `%LOCALAPPDATA%\VisualizadorMD`. |
| Editor | `src/VisualizadorMD/MainWindow.Editor.cs` | Modos Vista previa / Original / Editar, guardado y cambios pendientes. |
| Resaltado | `src/VisualizadorMD/MarkdownHighlighting.cs` | Colores de sintaxis Markdown para AvalonEdit, claro y oscuro. |
| Conversión PDF | `src/VisualizadorMD/PdfConverter.cs`, `MainWindow.Pdf.cs` | PDF → Markdown con PdfPig; abre el resultado en modo Editar. |

### Conversión de PDF a Markdown

```mermaid
flowchart LR
    PDF["archivo.pdf<br/>(Abrir, arrastrar,<br/>Abrir con o --pdf-a-md)"] --> PIG["PdfPig<br/>letras → palabras → bloques<br/>en orden de lectura"]
    PIG --> CLAS["Clasificación<br/>títulos por tamaño de letra,<br/>listas, negrita, enlaces"]
    CLAS --> LIMP["Limpieza<br/>encabezados/pies repetidos,<br/>números de página, guiones"]
    LIMP --> MD[("archivo.md<br/>+ archivo_imagenes/")]
    MD --> ED["Se abre en modo Editar<br/>para revisar"]
```

- El tamaño de letra más frecuente es el texto normal. Los tamaños mayores, de más grande a más chico, son `#`, `##`, `###` y `####`. Una línea corta toda en negrita es un título del nivel siguiente.
- Las viñetas pueden ser caracteres (`•`, `-`, los de Word en la fuente Symbol) o figuras dibujadas a la izquierda de la línea, como las de Chrome/Edge.
- Si el PDF no tiene texto en ninguna página (escaneado), no se escribe nada y la app avisa: no hay OCR.

### Modos de visualización

```mermaid
flowchart LR
    VP["Vista previa<br/>(WebView2)"] <-- "Ctrl+1 / Ctrl+2" --> OR["Original<br/>(AvalonEdit, solo lectura)"]
    OR <-- "Ctrl+2 / Ctrl+3" --> ED["Editar<br/>(AvalonEdit + WebView2)"]
    ED -- "escribís → 350 ms" --> LIVE["Vista previa en vivo<br/>(reemplaza el HTML del artículo,<br/>sin recargar la página)"]
    ED -- "Ctrl+S" --> DISCO[("Archivo .md<br/>misma codificación")]
```

- El editor siempre tiene cargado el archivo actual. En **Original** está en solo lectura y en **Editar** se puede modificar.
- Mientras hay cambios sin guardar (● en el título), la vista previa muestra el texto del editor, no el del disco.
- Si el archivo cambia en disco: sin cambios pendientes se recarga solo; con cambios pendientes la app pregunta antes de descartarlos.
- Al abrir otro documento, seguir un enlace o cerrar con cambios pendientes, la app pregunta si guardarlos.

## 2. Qué pasa al abrir un archivo

```mermaid
sequenceDiagram
    actor U as Usuario
    participant W as MainWindow
    participant V as WebView2
    participant R as MarkdownRenderer
    participant D as Disco

    U->>W: Abrir / arrastrar / "Abrir con" (C:\docs\a.md)
    W->>V: Navigate("https://visor.local/C:/docs/a.md")
    V->>W: WebResourceRequested (a.md)
    W->>D: leer a.md (UTF-8 o ANSI)
    W->>R: RenderPage(markdown)
    R-->>W: HTML completo
    W-->>V: respuesta 200 text/html
    V->>W: WebResourceRequested (img/logo.svg)
    W->>D: leer imagen
    W-->>V: respuesta 200 image/svg+xml
    V-->>U: documento con formato
    Note over W,D: FileSystemWatcher vigila a.md:<br/>al guardarse, espera 300 ms y recarga<br/>conservando la posición de scroll
```

Reglas de navegación (`NavigationStarting`):

- Un `.md` en `visor.local` se muestra en la app. Los enlaces relativos y `../` funcionan porque la URL refleja la ruta real.
- Otro archivo local (`.pdf`, `.xlsx`, una carpeta) se abre con su programa predeterminado.
- Los enlaces `http`, `https` y `mailto` se abren en el navegador o el cliente de correo.
- Si se suelta un `.md` sobre el documento, la app lo abre.

## 3. Compilación y release (MSI)

```mermaid
flowchart LR
    Dev["git tag v1.2.0<br/>git push origin v1.2.0"] --> GA["GitHub Actions<br/>release.yml (windows-latest)"]
    GA --> Pub["dotnet publish<br/>Release, win-x64, autocontenido"]
    Pub --> Wix["WiX Toolset 5<br/>installer/Package.wxs"]
    Wix --> MSI["VisualizadorMD-1.2.0-x64.msi"]
    MSI --> Rel["GitHub Release v1.2.0"]
    Rel --> PC["PC con Windows 10/11:<br/>doble clic en el .msi"]
```

Lo que hace el MSI al instalarse:

- Copia la app autocontenida a `C:\Program Files\Visualizador de Markdown\`. No hace falta tener .NET instalado.
- Crea un acceso directo en el menú Inicio para todos los usuarios.
- Registra la app en **Abrir con** para `.md` y `.markdown`, sin cambiar el programa predeterminado.
- Una versión nueva reemplaza a la anterior, porque el `UpgradeCode` es fijo, y se desinstala desde Configuración → Aplicaciones.
- Requisito del equipo: Microsoft Edge WebView2 Runtime (Windows 11 ya lo trae; en Windows 10 llega con Windows Update).
