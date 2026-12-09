---
titulo: Documento de prueba
---

# Documento de ejemplo

Texto con **negrita**, *cursiva*, ~~tachado~~, `código en línea` y un [enlace web](https://learn.microsoft.com/dotnet/).
Emojis: :rocket: :white_check_mark: — acentos y eñes: áéíóú ñ ¿? ¡!

> [!NOTE]
> Esto es una alerta estilo GitHub.

## Lista de tareas

- [x] Crear el proyecto
- [x] Renderizar Markdown
- [ ] Conquistar el mundo

## Tabla

| Cliente | Estado | Avance |
|:--------|:------:|-------:|
| ANS     | Activo |   80 % |
| IRB     | Activo |   65 % |

## Código

```csharp
var html = Markdig.Markdown.ToHtml("# Hola");
Console.WriteLine(html);
```

## Imagen relativa

![Logo](img/logo.svg)

## Enlace a otro documento

Ir a [otro documento](otro.md#segunda-seccion).

Nota al pie[^1].

[^1]: Las notas al pie también funcionan.
