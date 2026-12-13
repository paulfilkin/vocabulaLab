using System.Text;
using System.Xml;

namespace VocabulaLab.Translation;

/// <summary>
/// Writes a run's translation as TMX 1.4: one translation unit per segment, in the source's order, with the segment's
/// location as a property.  A segment without a translation has its source variant only, so the checks read it as
/// untranslated.
/// </summary>
public static class TmxWriter
{
    public static void Write(string path, string sourceLocale, string targetLocale, IReadOnlyList<SourceUnit> units,
        IReadOnlyDictionary<int, string> translations, string tool, string version)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var xml = XmlWriter.Create(path, settings);
        xml.WriteStartDocument();
        xml.WriteStartElement("tmx");
        xml.WriteAttributeString("version", "1.4");
        xml.WriteStartElement("header");
        xml.WriteAttributeString("creationtool", tool);
        xml.WriteAttributeString("creationtoolversion", version);
        xml.WriteAttributeString("datatype", "plaintext");
        xml.WriteAttributeString("segtype", "sentence");
        xml.WriteAttributeString("adminlang", "en");
        xml.WriteAttributeString("srclang", sourceLocale);
        xml.WriteAttributeString("o-tmf", tool);
        xml.WriteEndElement();
        xml.WriteStartElement("body");
        foreach (var unit in units)
        {
            xml.WriteStartElement("tu");
            xml.WriteStartElement("prop");
            xml.WriteAttributeString("type", "x-location");
            xml.WriteString(unit.Location);
            xml.WriteEndElement();
            Variant(xml, sourceLocale, unit.Source);
            if (translations.TryGetValue(unit.Number, out var target)) Variant(xml, targetLocale, target);
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndDocument();
    }

    private static void Variant(XmlWriter xml, string locale, string text)
    {
        xml.WriteStartElement("tuv");
        xml.WriteAttributeString("xml", "lang", null, locale);
        xml.WriteElementString("seg", text);
        xml.WriteEndElement();
    }
}
