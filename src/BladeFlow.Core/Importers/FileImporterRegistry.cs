using System;
using System.IO;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Importers;

public interface IVectorImporter
{
    VectorDocument Import(Stream stream, string fileName);
}

public static class FileImporterRegistry
{
    public static VectorDocument ImportFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"File not found: {filePath}");
        using var fs = File.OpenRead(filePath);
        return ImportStream(fs, Path.GetFileName(filePath));
    }

    public static VectorDocument ImportStream(Stream stream, string fileName)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        IVectorImporter importer = ext switch
        {
            ".dxf" => new DxfImporter(),
            ".plt" or ".hpgl" => new PltImporter(),
            ".svg" => new SvgImporter(),
            ".gcode" or ".nc" or ".tap" or ".ngc" => new GCodeImporter(),
            ".pdf" or ".ai" => new PdfAiImporter(),
            _ => throw new NotSupportedException($"Unsupported cut file extension '{ext}'. Supported: DXF, PLT, SVG, PDF, AI, G-Code.")
        };

        var doc = importer.Import(stream, fileName);
        for (int i = 0; i < doc.Layers.Count; i++)
        {
            doc.Layers[i].Order = i;
        }
        return doc;
    }
}
