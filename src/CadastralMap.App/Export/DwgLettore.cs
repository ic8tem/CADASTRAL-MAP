using CadastralMap.Core.Export;

namespace CadastralMap.App.Export;

/// <summary>
/// Lettura dei DWG con la libreria ACadSharp (MIT): il disegno viene riscritto come DXF di testo in memoria e letto da
/// <see cref="DxfLettore"/>, così DXF e DWG passano dalle stesse regole (linee, archi, punti, testi, blocchi).
/// </summary>
public static class DwgLettore
{
    public static DisegnoDxf Leggi(string path)
    {
        ACadSharp.CadDocument doc;
        try { doc = ACadSharp.IO.DwgReader.Read(path); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidDataException("DWG non leggibile (" + ex.Message + "). Prova a salvarlo da AutoCAD come DXF.");
        }
        var ms = new MemoryStream();
        using (var w = new ACadSharp.IO.DxfWriter(ms, doc, false)) w.Write();
        return DxfLettore.Leggi(ms.ToArray());
    }
}
