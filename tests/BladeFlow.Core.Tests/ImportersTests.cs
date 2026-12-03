using System;
using System.IO;
using System.Linq;
using System.Text;
using BladeFlow.Core.Importers;
using BladeFlow.Core.Models;
using Xunit;

namespace BladeFlow.Core.Tests;

public class ImportersTests
{
    private static string SamplesDir => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples"));

    [Fact]
    public void ImportsSampleDxfWithLayersAndOperations()
    {
        var doc = FileImporterRegistry.ImportFile(Path.Combine(SamplesDir, "demo_packaging.dxf"));
        Assert.Equal("DXF", doc.Format);
        Assert.Equal(3, doc.Layers.Count);
        Assert.Contains(doc.Layers, l => l.Name == "CUT_OUTER" && l.Operation == CutOperationType.OscillatingKnife);
        Assert.Contains(doc.Layers, l => l.Name == "CREASE" && l.Operation == CutOperationType.CreasingWheel);
        Assert.Contains(doc.Layers, l => l.Name == "KISS_CUT" && l.Operation == CutOperationType.KissCut);

        var bounds = doc.ComputeBounds();
        Assert.Equal(400.0, bounds.Width, 1);
        Assert.Equal(270.0, bounds.Height, 1);
    }

    [Fact]
    public void ImportsSamplePltWith40UnitsPerMm()
    {
        var doc = FileImporterRegistry.ImportFile(Path.Combine(SamplesDir, "demo_box.plt"));
        Assert.Equal("PLT", doc.Format);
        Assert.Equal(3, doc.Layers.Count);
        var bounds = doc.ComputeBounds();
        Assert.Equal(400.0, bounds.Width, 1);
        Assert.Equal(250.0, bounds.Height, 1);
    }

    [Fact]
    public void ImportsSampleSvgCorrectly()
    {
        var doc = FileImporterRegistry.ImportFile(Path.Combine(SamplesDir, "demo_signage.svg"));
        Assert.Equal("SVG", doc.Format);
        Assert.Equal(3, doc.Layers.Count);
        var bounds = doc.ComputeBounds();
        Assert.Equal(520.0, bounds.Width, 1);
    }

    [Fact]
    public void ImportsSampleGCodeWithArcs()
    {
        var doc = FileImporterRegistry.ImportFile(Path.Combine(SamplesDir, "demo_router.nc"));
        Assert.Equal("G-Code", doc.Format);
        Assert.Single(doc.Layers);
        Assert.Equal(CutOperationType.Router, doc.Layers[0].Operation);
        Assert.True(doc.Layers[0].Paths.Sum(p => p.Points.Count) > 15);
    }

    [Fact]
    public void ImportsMinimalVectorPdf()
    {
        // Build a valid minimal PDF 1.4 in memory containing a stroked rectangle (100x50 pt at 10,10)
        string streamBody = "1 0 0 RG 10 10 100 50 re S\n";
        var sb = new StringBuilder();
        sb.Append("%PDF-1.4\n");
        long o1 = sb.Length; sb.Append("1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n");
        long o2 = sb.Length; sb.Append("2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n");
        long o3 = sb.Length; sb.Append("3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 600 600] /Contents 4 0 R >> endobj\n");
        long o4 = sb.Length; sb.Append($"4 0 obj << /Length {streamBody.Length} >> stream\n{streamBody}endstream endobj\n");
        long xref = sb.Length;
        sb.Append("xref\n0 5\n0000000000 65535 f \n");
        sb.Append($"{o1:D10} 00000 n \n{o2:D10} 00000 n \n{o3:D10} 00000 n \n{o4:D10} 00000 n \n");
        sb.Append($"trailer << /Size 5 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");

        using var ms = new MemoryStream(Encoding.ASCII.GetBytes(sb.ToString()));
        var doc = FileImporterRegistry.ImportStream(ms, "label.pdf");
        Assert.Equal("PDF", doc.Format);
        Assert.Single(doc.Layers);
        var bounds = doc.ComputeBounds();
        Assert.InRange(bounds.Width, 35.0, 35.6); // 100 pt = 35.28 mm
    }
}
