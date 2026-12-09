using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace VisualizadorMD;

/// <summary>Resaltado de sintaxis Markdown para el editor, en versión clara y oscura.</summary>
public static class MarkdownHighlighting
{
    private static IHighlightingDefinition? _light, _dark;

    public static IHighlightingDefinition Get(bool dark) => dark
        ? _dark ??= Load(heading: "#79C0FF", code: "#A5D6FF", quote: "#8B949E", link: "#D2A8FF", list: "#FFA657", html: "#7EE787", comment: "#6E7681")
        : _light ??= Load(heading: "#0550AE", code: "#0A3069", quote: "#57606A", link: "#8250DF", list: "#953800", html: "#116329", comment: "#6E7781");

    private static IHighlightingDefinition Load(string heading, string code, string quote, string link, string list, string html, string comment)
    {
        var xshd = $$"""
            <SyntaxDefinition name="Markdown" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
              <Color name="Heading" foreground="{{heading}}" fontWeight="bold" />
              <Color name="Strong" fontWeight="bold" />
              <Color name="Emphasis" fontStyle="italic" />
              <Color name="Code" foreground="{{code}}" />
              <Color name="Quote" foreground="{{quote}}" fontStyle="italic" />
              <Color name="Link" foreground="{{link}}" />
              <Color name="List" foreground="{{list}}" fontWeight="bold" />
              <Color name="Html" foreground="{{html}}" />
              <Color name="Comment" foreground="{{comment}}" />
              <RuleSet>
                <Span color="Code" multiline="true">
                  <Begin>^\s*(```|~~~)</Begin>
                  <End>^\s*(```|~~~)</End>
                </Span>
                <Span color="Comment" multiline="true">
                  <Begin>&lt;!--</Begin>
                  <End>--&gt;</End>
                </Span>
                <Rule color="Heading">^\#{1,6}\s.*</Rule>
                <Rule color="Heading">^(=+|-{3,})\s*$</Rule>
                <Rule color="Quote">^\s*&gt;.*</Rule>
                <Rule color="List">^\s*([-*+]|\d+[.)])(\s+\[[ xX]\])?(?=\s)</Rule>
                <Rule color="Code">`[^`\r\n]+`</Rule>
                <Rule color="Strong">\*\*(?=\S).+?(?&lt;=\S)\*\*</Rule>
                <Rule color="Strong">__(?=\S).+?(?&lt;=\S)__</Rule>
                <Rule color="Emphasis">(?&lt;![\w*])\*(?=[^\s*]).+?(?&lt;=\S)\*(?!\*)</Rule>
                <Rule color="Emphasis">(?&lt;!\w)_(?=\S).+?(?&lt;=\S)_(?!\w)</Rule>
                <Rule color="Link">!?\[[^\]\r\n]*\]\([^)\r\n]*\)</Rule>
                <Rule color="Link">!?\[[^\]\r\n]*\]\[[^\]\r\n]*\]</Rule>
                <Rule color="Link">^\s*\[[^\]\r\n]+\]:\s.*</Rule>
                <Rule color="Link">&lt;(https?|mailto):[^&gt;\s]+&gt;</Rule>
                <Rule color="Html">&lt;/?[A-Za-z][^&gt;\r\n]*&gt;</Rule>
              </RuleSet>
            </SyntaxDefinition>
            """;
        using var reader = XmlReader.Create(new StringReader(xshd));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
