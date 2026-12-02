using System.Security;

namespace VocabulaLab.Tests;

/// <summary>Bilingual files the tests make.</summary>
internal static class TestFiles
{
    /// <summary>An SDLXLIFF file with one segment per pair; a null target leaves the segment empty.</summary>
    public static string Sdlxliff(string folder, string name, string source, string target, params (string Source, string? Target)[] pairs)
    {
        var units = string.Concat(pairs.Select((p, i) =>
            $"""
            <trans-unit id="u{i + 1}">
              <source>{SecurityElement.Escape(p.Source)}</source>
              <seg-source><mrk mtype="seg" mid="{i + 1}">{SecurityElement.Escape(p.Source)}</mrk></seg-source>
              <target><mrk mtype="seg" mid="{i + 1}">{SecurityElement.Escape(p.Target ?? "")}</mrk></target>
              <sdl:seg-defs><sdl:seg id="{i + 1}" conf="{(p.Target is null ? "Draft" : "Translated")}"/></sdl:seg-defs>
            </trans-unit>
            """));
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xliff version="1.2" xmlns="urn:oasis:names:tc:xliff:document:1.2" xmlns:sdl="http://sdl.com/FileTypes/SdlXliff/1.0">
              <file original="test.docx" source-language="{source}" target-language="{target}" datatype="x-sdlfilterframework2">
                <body>{units}</body>
              </file>
            </xliff>
            """);
        return path;
    }
}
