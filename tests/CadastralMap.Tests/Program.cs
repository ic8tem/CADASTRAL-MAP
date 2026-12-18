using System.Globalization;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Export;
using CadastralMap.Core.Geo;

// Collaudo del nucleo di calcolo di CADASTRAL-MAP (senza interfaccia).
// Uso: dotnet run -- [cartella di uscita]
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");
string outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
Directory.CreateDirectory(outDir);
int fail = 0, ok = 0;
void Check(string name, bool cond, string detail = "")
{
    if (cond) { ok++; Console.WriteLine($"  OK   {name} {detail}"); }
    else { fail++; Console.WriteLine($"  FAIL {name} {detail}"); }
}

Console.WriteLine("== Proiezioni (riferimento: PROJ/pyproj)");
var refs = new (double Lat, double Lon, double E33, double N33, double E32, double N32, double GbE, double GbNE, double GbW, double GbNW)[]
{
    (40.5507, 14.2425, 435862.1567, 4489158.0945, 943979.1760, 4502107.5971, 2455868.2863, 4489165.0636, 1944013.1818, 4502115.7680),
    (45.4642, 9.19, 45808.2910, 5050962.2410, 514853.4959, 5034536.7961, 2065808.8622, 5050980.9981, 1514881.4906, 5034556.8124),
    (38.1157, 13.3615, 356365.6777, 4219920.1902, 882414.2359, 4227646.3021, 2376362.669, 4219918.778, double.NaN, double.NaN),
    (41.9028, 12.4964, 292335.3131, 4642015.4999, 790023.4812, 4644898.2805, 2312339.1985, 4642025.7903, 1790055.1081, 4644909.7780),
    (40.6, 18.2, 770767.0989, 4499278.2500, 1278900.6932, 4535240.9894, 2790779.5620, 4499284.4498, 2278941.1963, 4535248.5387),
};
foreach (var r in refs)
{
    var (e, n) = Crs.ToUtm(33, r.Lat, r.Lon);
    Check($"UTM33 {r.Lat},{r.Lon}", Math.Abs(e - r.E33) < 0.002 && Math.Abs(n - r.N33) < 0.002, $"dE={e - r.E33:0.0000} dN={n - r.N33:0.0000}");
    var (e2, n2) = Crs.ToUtm(32, r.Lat, r.Lon);
    Check($"UTM32 {r.Lat},{r.Lon}", Math.Abs(e2 - r.E32) < 0.01 && Math.Abs(n2 - r.N32) < 0.01, $"dE={e2 - r.E32:0.0000} dN={n2 - r.N32:0.0000}");
    var (la, lo) = Crs.FromUtm(33, e, n);
    Check($"UTM33 inversa", Math.Abs(la - r.Lat) < 1e-9 && Math.Abs(lo - r.Lon) < 1e-9, $"dLat={(la - r.Lat) * 1e9:0.00}e-9");
    var gbE = Crs.ToGaussBoaga(r.Lat, r.Lon, Crs.Fuso.Est);
    Check($"GB Est", Math.Abs(gbE.E - r.GbE) < 0.02 && Math.Abs(gbE.N - r.GbNE) < 0.02, $"dE={gbE.E - r.GbE:0.0000} dN={gbE.N - r.GbNE:0.0000}");
    var gbW = Crs.ToGaussBoaga(r.Lat, r.Lon, Crs.Fuso.Ovest);
    if (!double.IsNaN(r.GbW)) Check($"GB Ovest", Math.Abs(gbW.E - r.GbW) < 0.01 && Math.Abs(gbW.N - r.GbNW) < 0.01, $"dE={gbW.E - r.GbW:0.0000} dN={gbW.N - r.GbNW:0.0000}");
    var back = Crs.FromGaussBoaga(gbE.E, gbE.N, Crs.Fuso.Est);
    Check($"GB inversa", Math.Abs(back.Lat - r.Lat) < 1e-7 && Math.Abs(back.Lon - r.Lon) < 1e-7, $"d={(back.Lat - r.Lat) * 111000:0.000} m");
}

Console.WriteLine("== Riferimenti catastali");
var cr = CadastralRef.Parse("G886_001400.2317");
Check("Parse rif", cr is { CodiceComune: "G886", Foglio: 14, Particella: "2317", Allegato: "", Sezione: "" });
var cr2 = CadastralRef.Parse("A001B_0012A0.15/3");
Check("Parse sezione+allegato", cr2 is { Sezione: "B", Foglio: 12, Allegato: "A", Particella: "15/3" }, cr2?.FoglioRef ?? "");
Check("FoglioRef", cr!.FoglioRef == "G886_001400");
Check("ParseFoglio 12A", CadastralRef.ParseFoglio("12A") == (12, "A", ""));
Check("Normalizza 0042", CadastralRef.NormalizeParticella("0042") == "42");

Console.WriteLine("== Comuni e confini");
var comuni = Comuni.Load();
Check("Comuni caricati", comuni.All.Count > 7800, comuni.All.Count.ToString());
var capri = comuni.Resolve("Capri (NA)");
Check("Capri", capri?.Codice == "B696" && capri.Ingombro != null);
Check("Suggerimenti 'anac'", comuni.Suggest("anac").Any(c => c.Nome == "Anacapri"));
Check("Normalizza accenti", Comuni.Normalize("Forlì") == "forli");
var confini = Confini.Load();
Check("Capri in Italia", confini.Classifica(14.2425, 40.5507).Pos == PosizioneTerritorio.Italia);
Check("Mare vicino Capri (300 m) in tolleranza", confini.Classifica(14.2600, 40.5560).Pos == PosizioneTerritorio.Italia);
Check("Parigi fuori", confini.Classifica(2.35, 48.85).Pos == PosizioneTerritorio.FuoriItalia);
Check("San Marino escluso", confini.Classifica(12.4467, 43.9356).Pos == PosizioneTerritorio.Escluso);
Check("Vaticano escluso", confini.Classifica(12.4534, 41.9029).Pos == PosizioneTerritorio.Escluso);
Check("Golfo di Napoli aperto fuori", confini.Classifica(14.10, 40.70).Pos == PosizioneTerritorio.FuoriItalia);

Console.WriteLine("== GML");
var gml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "parcels.gml"));
var page = GmlParser.Parse(gml);
Check("3 particelle", page.Features.Count == 3);
Check("next", page.NextUrl?.Contains("STARTINDEX=3") == true);
var p100 = page.Features.First(f => f.Label == "100");
Check("rif 100", p100.Ref?.Foglio == 7 && p100.Ref.Particella == "100");
var c100 = p100.Polygons[0].Centroid();
Check("contiene il baricentro", p100.Contains(c100.X, c100.Y));
var utmPoly = p100.Polygons[0].Transform(p => { var (e, n) = Crs.ToUtm(33, p.Y, p.X); return new PointD(e, n); });
Check("area 100 plausibile", utmPoly.Area() is > 50 and < 1000, $"{utmPoly.Area():0.0} m²");

Console.WriteLine("== Formato carta");
var (w, h) = PaperSize.Calcola(250, 250, 500);
Check("1000 px × 0,25 m a 1:500 = 50 cm", Math.Abs(w - 50) < 1e-9 && Math.Abs(h - 50) < 1e-9);
Check("A0 superato", PaperSize.Stato(130, 80) == StatoFoglio.OltreA0);
Check("limite", PaperSize.Stato(600, 10) == StatoFoglio.OltreLimite);
Check("passo crocette 1:500", PaperSize.PassoCrocette(500) == 25, PaperSize.PassoCrocette(500).ToString());

Console.WriteLine("== Esportazione PDF e DXF");
var model = new ExportModel
{
    Zone = 33,
    Extent = new BBox(435900, 4489150, 436000, 4489250), // 100 m × 100 m
    Scala = 500,
    Stili = StyleSet.Predefinito(),
    CartiglioAttivo = true,
    AngoloCartiglio = AngoloCartiglio.BassoDestra,
};
// porta le particelle di prova vicino all'estensione
foreach (var f in page.Features)
{
    var polys = f.Polygons.Select(p => p.Transform(q => { var (e, n) = Crs.ToUtm(33, q.Y, q.X); return new PointD(e, n); })).ToList();
    model.Particelle.Add(new ExportParcel { Ref = f.RefText, Label = f.Label, Polygons = polys, Selezionata = f.Label == "100" });
}
model.Fogli.Add(new ExportFoglio { Ref = "B696_000700", Label = "7", Polygons = new() { new Polygon(new[] { new[] { new PointD(435920, 4489160), new PointD(435990, 4489160), new PointD(435990, 4489240), new PointD(435920, 4489240) } }) } });
var ext = model.Particelle.SelectMany(p => p.Polygons).Aggregate(BBox.Empty, (b, p) => b.Union(p.Bounds)).Expand(15);
model = new ExportModel { Zone = 33, Extent = ext, Scala = 500, Stili = StyleSet.Predefinito() };
foreach (var f in page.Features)
{
    var polys = f.Polygons.Select(p => p.Transform(q => { var (e, n) = Crs.ToUtm(33, q.Y, q.X); return new PointD(e, n); })).ToList();
    model.Particelle.Add(new ExportParcel { Ref = f.RefText, Label = f.Label, Polygons = polys, Selezionata = f.Label == "100" });
}
var selRefs = page.Features.Where(f => f.Label == "100").Select(f => f.Ref!).ToList();
model.RigheCartiglio.AddRange(Cartiglio.Costruisci(selRefs, comuni, 500, 33, "Ortofoto AGEA 2012", "Mario Rossi", new DateTime(2026, 11, 25)));
model.Attribuzioni.Add(AdeClient.Attribution);
// immagine RGBA di prova (gradiente semitrasparente) come vestizioni
int iw = 64, ih = 48; var rgba = new byte[iw * ih * 4];
for (int y = 0; y < ih; y++) for (int x = 0; x < iw; x++) { int i = (y * iw + x) * 4; rgba[i] = (byte)(x * 4); rgba[i + 1] = (byte)(y * 5); rgba[i + 2] = 128; rgba[i + 3] = 90; }
model.Vestizioni.Add(new PlacedImage { Data = rgba, PixelWidth = iw, PixelHeight = ih, TopLeft = new PointD(ext.MinX, ext.MaxY), TopRight = new PointD(ext.MaxX, ext.MaxY), BottomLeft = new PointD(ext.MinX, ext.MinY) });
// originale d'impianto (JPEG in grigio) ruotato, frazionamento, barra di scala e Nord
var oiJpg = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dati", "originali", "B696"), "*.jpg").OrderBy(f => new FileInfo(f).Length).FirstOrDefault();
if (oiJpg != null)
{
    using var fsj = File.OpenRead(oiJpg); var (jw, jh) = OriginaleImpianto.DimensioniJpeg(fsj);
    model.Originali.Add(new PlacedImage { Data = File.ReadAllBytes(oiJpg), IsJpeg = true, PixelWidth = jw, PixelHeight = jh,
        TopLeft = new PointD(ext.MinX, ext.MaxY - 10), TopRight = new PointD(ext.MaxX, ext.MaxY), BottomLeft = new PointD(ext.MinX + 10, ext.MinY) });
}
model.Frazionamento.Add((new PointD(ext.MinX + 20, ext.MinY + 10), new PointD(ext.MinX + 20, ext.MaxY - 10)));
model.FrazionamentoTesti.Add((new PointD(ext.MinX + 30, ext.MinY + 40), "1: 523,40 m²"));
model.RilievoLinee.Add((new List<PointD> { new(ext.MinX + 25, ext.MinY + 25), new(ext.MinX + 60, ext.MinY + 30), new(ext.MinX + 55, ext.MinY + 60) }, true));
model.RilievoTesti.Add((new PointD(ext.MinX + 26, ext.MinY + 26), "12.34"));
model.Appoggi.Add((new PointD(ext.MinX + 60, ext.MinY + 30), "A1"));
model.TabellaSuperfici.Add(new[] { "Particella", "Superficie m²" });
model.TabellaSuperfici.Add(new[] { "Fg. 7 part. 100", "1.523,40" });
model.TabellaSuperfici.Add(new[] { "Parte 1", "523,40" });
string pdfPath = Path.Combine(outDir, "prova.pdf");
using (var fs = File.Create(pdfPath)) PdfExporter.Export(model, fs);
Check("PDF scritto", new FileInfo(pdfPath).Length > 1000, $"{new FileInfo(pdfPath).Length} byte, {model.PaperWidthMm:0.0}×{model.PaperHeightMm:0.0} mm");
{
    var testoPdf = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdfPath));
    Check("PDF: originale, frazionamento, scala e Nord", (oiJpg == null || testoPdf.Contains("/DCTDecode")) && testoPdf.Contains("Frazionamento") && testoPdf.Contains("Scala e Nord") && testoPdf.Contains("Rilievo") && testoPdf.Contains("Tabella superfici"), oiJpg == null ? "senza originale" : Path.GetFileName(oiJpg));
}

var bar = Polygon.Centroid(model.Particelle.Where(p => p.Selezionata).SelectMany(p => p.Polygons));
foreach (var v in DxfWriter.Versioni)
    foreach (var orig in new[] { OrigineDxf.BaricentroSelezione, OrigineDxf.Utm, OrigineDxf.GaussBoaga })
    {
        string path = Path.Combine(outDir, $"prova_{v.Id}_{orig}.dxf");
        using var fs = File.Create(path);
        var res = DxfExporter.Export(model, v.Id, orig, fs, bar);
        Check($"DXF {v.Id} {orig}", fs.Length > 5000, res.Sistema + (res.ColoriConvertiti ? " (colori ACI)" : ""));
    }

Console.WriteLine("== DXF con immagini collegate");
{
    var e = model.Extent;
    var imm = new List<DxfImmagine>
    {
        new(DxfExporter.LayerFoto, "prova_fondo.jpg", 800, 600, new PointD(e.MinX, e.MaxY), new PointD(e.MaxX, e.MaxY), new PointD(e.MinX, e.MinY), false),
        new(DxfExporter.LayerMappa, "prova_vestizioni.png", 1600, 1200, new PointD(e.MinX, e.MaxY), new PointD(e.MaxX, e.MaxY), new PointD(e.MinX, e.MinY), true),
    };
    foreach (var v in DxfWriter.Versioni)
        foreach (var orig in new[] { OrigineDxf.Utm, OrigineDxf.GaussBoaga })
        {
            string path = Path.Combine(outDir, $"img_{v.Id}_{orig}.dxf");
            using var fs = File.Create(path);
            DxfExporter.Export(model, v.Id, orig, fs, bar, imm);
            Check($"DXF immagini {v.Id} {orig}", fs.Length > 5000);
        }
    File.WriteAllText(Path.Combine(outDir, "img_extent.txt"), FormattableString.Invariant($"{e.MinX} {e.MinY} {e.MaxX} {e.MaxY}"));
}

Console.WriteLine("== File .prj IGM");
foreach (var e in new[] { 7791, 7792, 7793, 3003, 3004 })
    Check($"prj {e}", PrjIgm.Testo(e)?.StartsWith("PROJCS[") == true);
using (var ms = new MemoryStream())
{
    var r1 = DxfExporter.Export(model, "R2018", OrigineDxf.Utm, ms, bar);
    var r2 = DxfExporter.Export(model, "R2018", OrigineDxf.GaussBoaga, new MemoryStream(), bar);
    var r3 = DxfExporter.Export(model, "R2018", OrigineDxf.BaricentroSelezione, new MemoryStream(), bar);
    Check("EPSG UTM 33 = 7792, GB Est = 3004, locale nessuno", r1.Epsg == 7792 && r2.Epsg == 3004 && r3.Epsg == null, $"{r1.Sistema} | {r2.Sistema}");
}

Console.WriteLine("== Aggancio Cassini-Soldner");
{
    // parametri veri: rotazione 0,7°, scala 1,0003, traslazione
    double ang = 0.7 * Math.PI / 180, sc = 1.0003;
    double A = sc * Math.Cos(ang), B = sc * Math.Sin(ang), C = -431000, D = -4484000;
    (double, double) Vero(double e, double n) => (A * e - B * n + C, B * e + A * n + D);
    var ag = new AggancioCassini { Nome = "prova" };
    var pts = new[] { (435900.0, 4489150.0), (436300.0, 4489900.0), (435200.0, 4488700.0), (437100.0, 4489400.0) };
    var rnd = new Random(1);
    foreach (var (e, n) in pts)
    {
        var (y, x) = Vero(e, n);
        var (pla, plo) = Crs.FromUtm(33, e, n);
        ag.Punti.Add(new PuntoAggancio { Nome = "PF", CsX = x + (rnd.NextDouble() - 0.5) * 0.4, CsY = y + (rnd.NextDouble() - 0.5) * 0.4, Lat = pla, Lon = plo });
    }
    var hc = ag.Calcola(33)!;
    Check("Helmert: scala e rotazione ritrovate", Math.Abs(hc.Scala - sc) < 2e-4 && Math.Abs(hc.RotazioneGradi - 0.7) < 0.02, $"scala {hc.Scala:0.000000} rot {hc.RotazioneGradi:0.0000}° sqm {hc.ScartoQuadraticoMedio:0.000} m");
    Check("Helmert: scarti sotto 0,4 m", hc.Scarti.All(x => x < 0.4));
    var (ie, inn) = hc.Inversa(hc.Applica(436000, 4489000).Est, hc.Applica(436000, 4489000).Nord);
    Check("Helmert: inversa", Math.Abs(ie - 436000) < 1e-6 && Math.Abs(inn - 4489000) < 1e-6);
    var ag2 = new AggancioCassini { Punti = { ag.Punti[0], ag.Punti[1] } };
    Check("Helmert con 2 punti: esatto", ag2.Calcola(33)!.Scarti.All(x => x < 1e-6));
    using var ms = new MemoryStream();
    var rc = DxfExporter.Export(model, "R2018", OrigineDxf.CassiniSoldner, ms, bar, null, hc, "prova");
    var txt = System.Text.Encoding.UTF8.GetString(ms.ToArray());
    Check("DXF Cassini-Soldner scritto", ms.Length > 5000 && rc.Epsg == null, rc.Sistema);

    Console.WriteLine("== Posizione geografica nel DXF (GEODATA)");
    foreach (var (orig, nome) in new[] { (OrigineDxf.Utm, "utm"), (OrigineDxf.GaussBoaga, "gb"), (OrigineDxf.CassiniSoldner, "cassini"), (OrigineDxf.BaricentroSelezione, "locale") })
    {
        string pathGeo = Path.Combine(outDir, $"geodata_{nome}.dxf");
        DxfExportResult rg;
        using (var fg = File.Create(pathGeo)) rg = DxfExporter.Export(model, "R2018", orig, fg, bar, null, hc, "prova", geolocalizza: true);
        var righe = File.ReadAllText(pathGeo).Replace("\r\n", "\n").Split('\n');
        // coppie (codice, valore)
        var coppie = new List<(string C, string V)>();
        for (int i = 0; i + 1 < righe.Length; i += 2) coppie.Add((righe[i].Trim(), righe[i + 1]));
        int iGeo = coppie.FindIndex(p => p.C == "0" && p.V == "GEODATA");
        int iMs = coppie.FindIndex(p => p.C == "2" && p.V == "*Model_Space");
        var handle = coppie.Where(p => p.C == "5").Select(p => p.V.Trim()).ToList();
        int seed = Convert.ToInt32(coppie[coppie.FindIndex(p => p.C == "9" && p.V == "$HANDSEED") + 1].V.Trim(), 16);
        string Val(int code, int da) => coppie.Skip(da).First(p => p.C == code.ToString()).V;
        double Num(int code, int da) => double.Parse(Val(code, da), System.Globalization.CultureInfo.InvariantCulture);
        bool xdict = iMs > 0 && coppie.Skip(iMs - 6).Take(6).Any(p => p.C == "102" && p.V == "{ACAD_XDICTIONARY");
        bool valido = rg.Geolocalizzato && iGeo > 0 && xdict && handle.Count == handle.Distinct().Count() && handle.All(h => Convert.ToInt32(h, 16) <= seed)
                  && coppie.Any(p => p.C == "1" && p.V == "GEODATA") && coppie.Any(p => p.C == "3" && p.V == "ACAD_GEOGRAPHICDATA");
        string dett = "";
        if (iGeo > 0)
        {
            // il centro dell'area esportata: (10,20) nel disegno corrisponde a (11,21) in UTM
            var c = model.Extent.Center;
            double scalaUnita = Num(40, iGeo), nx = Num(12, iGeo), ny = Num(22, iGeo);
            valido &= Math.Abs(Num(11, iGeo) - c.X) < 1e-6 && Math.Abs(Num(21, iGeo) - c.Y) < 1e-6 && Math.Abs(nx * nx + ny * ny - 1) < 1e-9;
            double rot = Math.Atan2(-nx, ny) * 180 / Math.PI;
            if (orig == OrigineDxf.Utm || orig == OrigineDxf.BaricentroSelezione) valido &= Math.Abs(scalaUnita - 1) < 1e-9 && Math.Abs(rot) < 1e-9;
            if (orig == OrigineDxf.CassiniSoldner) valido &= Math.Abs(scalaUnita * hc.Scala - 1) < 1e-6 && Math.Abs(rot - hc.RotazioneGradi) < 0.01;
            dett = $"scala unità {scalaUnita:0.000000}, Nord ruotato di {rot:0.0000}°";
        }
        Check($"GEODATA {nome}", valido, dett);
    }
    using (var m0 = new MemoryStream())
    {
        var r0 = DxfExporter.Export(model, "R2000", OrigineDxf.Utm, m0, bar, geolocalizza: true);
        var t0 = System.Text.Encoding.ASCII.GetString(m0.ToArray());
        Check("GEODATA non scritto in AutoCAD 2000", !r0.Geolocalizzato && r0.GeolocalizzazioneNonSupportata && !t0.Contains("GEODATA"));
    }
    var xml = DxfWriter.XmlUtmEtrs89(33);
    Check("XML del sistema UTM 33 leggibile", System.Xml.Linq.XDocument.Parse(xml.Replace("encoding=\"UTF-16\"", "")).Root?.Name.LocalName == "Dictionary" && xml.Contains("<Value uom=\"degree\">15</Value>"));
}

Console.WriteLine("== Aggancio reale: Capri, PF dalle monografie e spigoli della mappa AdE");
{
    var ag = new AggancioCassini { Nome = "Capri" };
    // PF12/0040 (part. 455, spigolo SO fabbricato), PF14/0010 (part. 133), PF19/0020 (part. 1472)
    ag.Punti.Add(new PuntoAggancio { Nome = "PF12/4", CsX = 4829.593, CsY = 4295.851, Lat = 40.5469286, Lon = 14.2353716 });
    ag.Punti.Add(new PuntoAggancio { Nome = "PF14/1", CsX = 5793.4, CsY = 4047, Lat = 40.5556145, Lon = 14.2324460 });
    ag.Punti.Add(new PuntoAggancio { Nome = "PF19/2", CsX = 5722.710, CsY = 4281.900, Lat = 40.5549753, Lon = 14.2352190 });
    var hr = ag.Calcola(33)!;
    Check("Capri: scarti sotto 5 cm", hr.Scarti.All(x => x < 0.05), string.Join(" ", hr.Scarti.Select(x => x.ToString("0.000"))));
    Check("Capri: scala entro 200 ppm, rotazione ~0,57°", Math.Abs(hr.Scala - 1) < 2e-4 && Math.Abs(hr.RotazioneGradi - 0.565) < 0.01,
        $"{(hr.Scala - 1) * 1e6:0} ppm, {hr.RotazioneGradi:0.0000}°");
}

Console.WriteLine("== CXF: lettura e aggancio automatico");
{
    // CXF sintetico: le 3 particelle di prova portate in un sistema catastale locale noto, con assi X=Nord, Y=Est come nelle monografie
    double ang = 0.565 * Math.PI / 180, sc = 0.999905;
    double A = sc * Math.Cos(ang), B = sc * Math.Sin(ang), C = -431500, D = -4482800;
    (double Est, double Nord) Vero(double e, double n) => (A * e - B * n + C, B * e + A * n + D);
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("MAPPA").AppendLine("B696_000400").AppendLine("2000");
    var inv = CultureInfo.InvariantCulture;
    foreach (var f in page.Features)
    {
        var ring = f.Polygons.OrderByDescending(p => p.Area()).First().Exterior;
        var pts = ring.Select(q => { var (e, n) = Crs.ToUtm(33, q.Y, q.X); return Vero(e, n); }).ToList();
        sb.AppendLine("BORDO").AppendLine(f.Label).AppendLine("1").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine(pts.Count.ToString());
        foreach (var (est, nord) in pts) sb.AppendLine(nord.ToString("0.000", inv)).AppendLine(est.ToString("0.000", inv));
    }
    var f0 = page.Features[0].Polygons[0].Exterior[0];
    var (pe, pn) = Crs.ToUtm(33, f0.Y, f0.X);
    var (pfE, pfN) = Vero(pe, pn);
    sb.AppendLine("TESTO").AppendLine("prova").AppendLine("1").AppendLine("0").AppendLine("10").AppendLine("10");
    sb.AppendLine("FIDUCIALE").AppendLine("12").AppendLine("PF").AppendLine(pfN.ToString("0.000", inv)).AppendLine(pfE.ToString("0.000", inv)).AppendLine("0").AppendLine("0");
    sb.AppendLine("LINEA").AppendLine("1").AppendLine("2").AppendLine("0").AppendLine("0").AppendLine("1").AppendLine("1");
    sb.AppendLine("EOF");
    var cxf = CxfFoglio.Leggi(new StringReader(sb.ToString()));
    Check("CXF letto", cxf.Particelle.Count() == page.Features.Count && cxf.Fiduciali.Count == 1 && cxf.Testi == 1 && cxf.Linee == 1 && cxf.NumeroFoglio == 4);
    Check("CXF: sistema catastale riconosciuto", cxf.Sistema == SistemaCxf.CatastaleLocale);
    var es = CxfAnalisi.Analizza(cxf, page.Features);
    Check("CXF: aggancio automatico trovato", es.Aggancio != null && es.Problema == null, es.Problema ?? "");
    if (es.Aggancio != null)
    {
        Check("CXF: scala, rotazione e scarto", Math.Abs(es.Aggancio.Scala - sc) < 2e-5 && Math.Abs(es.Aggancio.RotazioneGradi - 0.565) < 0.001 && es.ScartoMedio < 0.01,
            $"{(es.Aggancio.Scala - 1) * 1e6:0} ppm, {es.Aggancio.RotazioneGradi:0.0000}°, sqm {es.ScartoMedio:0.000} m su {es.VerticiUsati} spigoli");
        var pf = es.Fiduciali[0];
        var (ue, un) = Crs.ToUtm(33, pf.Lat, pf.Lon);
        // georeferenziazione del file: il primo spigolo torna sulla mappa
        var g0 = cxf.Bordi[0].Anelli[0][0];
        var (gla, glo) = es.Georef!.ToLatLon(g0.X, g0.Y);
        var (ge, gn) = Crs.ToUtm(33, gla, glo);
        var o0 = page.Features.First(f => f.Label == cxf.Bordi[0].Codice).Polygons.OrderByDescending(p => p.Area()).First().Exterior[0];
        var (oe, on) = Crs.ToUtm(33, o0.Y, o0.X);
        Check("CXF: georeferenziazione del file", Math.Abs(ge - oe) < 0.01 && Math.Abs(gn - on) < 0.01);
        // stesso foglio anche in UTM (ETRF2000): aggancio sugli spigoli corrispondenti
        var sb2 = new System.Text.StringBuilder();
        sb2.AppendLine("MAPPA").AppendLine("B696_000400").AppendLine("2000");
        foreach (var f in page.Features)
        {
            var ring = f.Polygons.OrderByDescending(p => p.Area()).First().Exterior;
            sb2.AppendLine("BORDO").AppendLine(f.Label).AppendLine("1").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine("0").AppendLine(ring.Length.ToString());
            foreach (var q in ring) { var (e, n) = Crs.ToUtm(33, q.Y, q.X); sb2.AppendLine(e.ToString("0.000", inv)).AppendLine(n.ToString("0.000", inv)); }
        }
        sb2.AppendLine("EOF");
        var cxfUtm = CxfFoglio.Leggi(new StringReader(sb2.ToString()));
        Check("CXF: sistema UTM riconosciuto", cxfUtm.Sistema == SistemaCxf.Utm);
        var ec = CxfAnalisi.AnalizzaCoppia(cxf, cxfUtm, page.Features);
        Check("CXF coppia: aggancio su spigoli identici", ec.DaCoppia && ec.Aggancio != null && ec.ScartoMedio < 0.002 && Math.Abs(ec.Aggancio.RotazioneGradi - 0.565) < 0.001,
            $"{ec.VerticiUsati} spigoli, sqm {ec.ScartoMedio * 1000:0.0} mm");
        Check("CXF: fiduciale riportato in mappa", Math.Abs(ue - pe) < 0.01 && Math.Abs(un - pn) < 0.01 && pf.Nome == "PF12/0040" && Math.Abs(pf.CsX!.Value - pfN) < 1e-3, $"{pf.Nome} dE {ue - pe:0.000} dN {un - pn:0.000} dX {pf.CsX - pfN:0.000}");
    }
}

Console.WriteLine("== CXF reale dell'Agenzia (Capri, foglio 4, UTM ETRF2000)");
{
    string fr = Path.Combine(AppContext.BaseDirectory, "fixtures", "B696_000400.cxf");
    if (!File.Exists(fr)) fr = Path.Combine("tests", "CadastralMap.Tests", "fixtures", "B696_000400.cxf");
    if (File.Exists(fr))
    {
        var cxr = CxfFoglio.LeggiFile(fr)[0];
        Check("CXF reale: letto", cxr.NomeMappa == "B696_000400" && cxr.Particelle.Count() > 1000 && cxr.Fiduciali.Count == 14 && cxr.Testi > 0 && cxr.Linee > 0,
            $"{cxr.Particelle.Count()} particelle, {cxr.Bordi.Count} bordi, {cxr.Fiduciali.Count} fiduciali, {cxr.Testi} testi, {cxr.Simboli} simboli, {cxr.Linee} linee");
        Check("CXF reale: sistema UTM", cxr.Sistema == SistemaCxf.Utm);
        var gr = GeorefCxf.Diretta(cxr, 33);
        var pf12 = cxr.Fiduciali.First(f => f.Numero.Trim() == "12");
        var (rla, rlo) = gr.ToLatLon(pf12.X, pf12.Y);
        // PF12/0040 preso sullo spigolo della particella 455 della mappa online: 40,5469286 / 14,2353716
        var (e1, n1) = Crs.ToUtm(33, rla, rlo); var (e2, n2) = Crs.ToUtm(33, 40.5469286, 14.2353716);
        double dpf = Math.Sqrt((e1 - e2) * (e1 - e2) + (n1 - n2) * (n1 - n2));
        Check("CXF reale: PF12/0040 sullo spigolo della particella 455", cxr.NomeFiduciale(pf12) == "PF12/0040" && dpf < 0.10, $"{dpf * 100:0.0} cm");
        var geoR = CxfGeo.Converti(cxr, gr);
        Check("CXF reale: angoli dei testi in radianti", cxr.TestiCxf.All(t => t.Angolo >= -0.01 && t.Angolo <= 2 * Math.PI + 0.01) && geoR.Testi.Count == cxr.Testi);
    }
}

Console.WriteLine("== Ritaglio DXF");
var sq = new[] { new PointD(-5, -5), new PointD(5, -5), new PointD(5, 5), new PointD(-5, 5), new PointD(-5, -5) };
var cl = DxfExporter.ClipRing(sq, new BBox(0, -10, 10, 10));
Check("quadrato tagliato a metà: un tratto a U", cl.Count == 1 && cl[0].Count == 4, string.Join(" ", cl.Select(c => c.Count)));
Check("tutto dentro i limiti", cl.All(c => c.All(p => p.X >= -1e-9 && p.X <= 10 + 1e-9)));
Check("anello esterno scartato", DxfExporter.ClipRing(sq, new BBox(20, 20, 30, 30)).Count == 0);

Console.WriteLine("== Import QGIS e fonti");
{
    string qf = Path.Combine(AppContext.BaseDirectory, "fixtures", "progetto.qgs");
    if (!File.Exists(qf)) qf = Path.Combine("tests", "CadastralMap.Tests", "fixtures", "progetto.qgs");
    if (File.Exists(qf))
    {
        var liv = CadastralMap.Core.Imagery.QgisImport.Leggi(File.ReadAllText(qf));
        var g = liv.FirstOrDefault(l => l.Fonte.Tipo == CadastralMap.Core.Imagery.SourceKind.Xyz);
        Check("QGIS: XYZ Google trovato", g != null && g.Fonte.Url == "https://mt1.google.com/vt/lyrs=s&x={x}&y={y}&z={z}" && g.Fonte.Foto, g?.Fonte.Url ?? "");
        Check("QGIS: esclusi AdE e WMTS", liv.All(l => !l.Fonte.Url.Contains("agenziaentrate") && !l.Fonte.Url.Contains("porta-magna")), liv.Count.ToString());
        Check("QGIS: WMS PCN decodificato", liv.Any(l => l.Fonte.Url.StartsWith("http://wms.pcn.minambiente.it/ogc?map=/ms_ogc/") && l.Fonte.Layer == "OI.ORTOIMMAGINI.1994.33"));
        var src = CadastralMap.Core.Imagery.ImagerySources.DaUtente(g!.Fonte);
        Check("Tile Google", src.TileUrl(15, 17500, 12400, null) == "https://mt1.google.com/vt/lyrs=s&x=17500&y=12400&z=15" && src.Attribuzione.Contains("Google"));
    }
    var gs = CadastralMap.Core.Imagery.ImagerySources.ById("google");
    Check("Google in elenco, fuori dalla scelta automatica", gs != null && !CadastralMap.Core.Imagery.ImagerySources.Foto.Contains(gs)
        && gs.TileUrl(15, 1, 2, null) == "https://mt1.google.com/vt/lyrs=s&x=1&y=2&z=15");
    var cm = CadastralMap.Core.Imagery.ImagerySources.CmNapoli2025;
    Check("Copertura Napoli: Capri sì, Roma no", cm.Copre(14.24, 40.55) && !cm.Copre(12.5, 41.9));
}

Console.WriteLine("== TAF (Tabella Attuale dei punti Fiduciali) di Capri");
{
    string tf = Path.Combine(AppContext.BaseDirectory, "fixtures", "B696_prova.taf");
    if (!File.Exists(tf)) tf = Path.Combine("tests", "CadastralMap.Tests", "fixtures", "B696_prova.taf");
    var tutti = Taf.LeggiFile(tf);
    var cap = Taf.LeggiFile(tf, "B696");
    Check("TAF: righe lette e filtro per comune", tutti.Count == 90 && cap.Count == 89, $"{tutti.Count}/{cap.Count}");
    var t12 = cap.First(p => p.Nome == "PF12/0040");
    Check("TAF: PF12/0040", Math.Abs(t12.Nord - 4829.817) < 1e-6 && Math.Abs(t12.Est - 4295.712) < 1e-6 && t12.Attendibilita == 50
        && t12.Quota is double q && Math.Abs(q - 35.666) < 1e-6 && t12.Data == new DateTime(2009, 9, 16) && t12.Causale == "NA2009766751" && t12.Particella == "455",
        $"{t12.Nord} {t12.Est} att {t12.Attendibilita} quota {t12.Quota} {t12.Data:dd/MM/yyyy} {t12.Causale}");
    int gbn = cap.Count(p => p.Sistema == SistemaTaf.GaussBoagaEst), nv = cap.Count(p => p.Sistema == SistemaTaf.NonValide);
    Check("TAF: sistemi (Cassini, Gauss-Boaga Est, non validi)", gbn == 11 && nv == 1 && cap.First(p => p.Sistema == SistemaTaf.NonValide).Nome == "PF26/0020", $"GB {gbn}, non validi {nv}");
    Check("TAF: quota da determinare", cap.First(p => p.Nome == "PF24/0040").Quota == null);
    var t16 = cap.First(p => p.Nome == "PF16/0010");
    var (gla, glo) = Crs.FromGaussBoaga(t16.Est, t16.Nord, Crs.Fuso.Est);
    var (ge, gn) = Crs.ToUtm(33, gla, glo);
    double dgb = Math.Sqrt(Math.Pow(ge - 434706.621, 2) + Math.Pow(gn - 4490122.014, 2));
    Check("TAF: PF16/0010 da Gauss-Boaga vicino al CXF (7 parametri)", dgb < 4, $"{dgb:0.00} m");
    Check("TAF: uffici di scarico", Taf.UfficiPer("NA")[0] == "NA1" && Taf.UfficiPer("MB").Contains("MI1") && Taf.UrlScarico("NA1").EndsWith("tipofile=TAF&iduff=NA1"));

    // aggancio stimato sui fiduciali del CXF del foglio 4 rispetto alle coordinate TAF (punti con attendibilità 12 e 50)
    string fr4 = Path.Combine(AppContext.BaseDirectory, "fixtures", "B696_000400.cxf");
    if (!File.Exists(fr4)) fr4 = Path.Combine("tests", "CadastralMap.Tests", "fixtures", "B696_000400.cxf");
    if (File.Exists(fr4))
    {
        var c4 = CxfFoglio.LeggiFile(fr4)[0];
        var g4 = GeorefCxf.Diretta(c4, 33);
        var inMappa = new Dictionary<string, (double Lat, double Lon)>();
        foreach (var f in c4.Fiduciali) inMappa[c4.NomeFiduciale(f)] = g4.ToLatLon(f.X, f.Y);
        var coppie = cap.Where(p => p.Sistema == SistemaTaf.CassiniSoldner && inMappa.ContainsKey(p.Nome))
            .Select(p => { var (e, n) = Crs.ToUtm(33, inMappa[p.Nome].Lat, inMappa[p.Nome].Lon); return (e, n, p.Est, p.Nord); }).ToList();
        var h4 = Helmert2D.Stima(coppie)!;
        var gbCxf = new Dictionary<string, (double Lat, double Lon)>(inMappa) { ["PF16/0010"] = Crs.FromUtm(33, 434706.621, 4490122.014) };
        var pos = TafPosizioni.Calcola(cap, _ => (h4, 33), gbCxf);
        var p12 = pos.First(p => p.Punto.Nome == "PF12/0040");
        Check("TAF: PF12/0040 portato in mappa con l'aggancio", p12.Lat != null && p12.ScartoDaMappa < 5, $"{coppie.Count} punti, sqm {h4.ScartoQuadraticoMedio:0.00} m, scarto {p12.ScartoDaMappa:0.00} m");
        var p16 = pos.First(p => p.Punto.Nome == "PF16/0010");
        Check("TAF: Gauss-Boaga corretto sui fiduciali comuni", p16.ScartoDaMappa < 0.01 && p16.Metodo.Contains("corretto"), $"{p16.ScartoDaMappa:0.000} m");
        Check("TAF: PF24/0040 (assente dal CXF) posizionato", pos.First(p => p.Punto.Nome == "PF24/0040").Lat != null);
        Check("TAF: punto non valido senza posizione", pos.First(p => p.Punto.Nome == "PF26/0020").Lat == null);
    }
}

Console.WriteLine("== Base comune: versioni e impostazioni");
{
    Check("versioni: 1.0.3 < 1.0.10", Versione.Confronta("1.0.3", "1.0.10") < 0);
    Check("versioni: rc1 < rc2 < finale", Versione.Confronta("1.0.18-rc1", "1.0.18-rc2") < 0 && Versione.Confronta("v1.0.18-rc2", "1.0.18") < 0);
    Check("versioni: beta < rc, uguali con la v", Versione.Confronta("1.1.0-beta3", "1.1.0-rc1") < 0 && Versione.Confronta("v1.0.18", "1.0.18") == 0 && Versione.Confronta("1.0.18", "1.0.17.9") > 0);
    var js = "{\"CacheGiorni\": 9, \"VoceDiUnaVersioneFutura\": {\"a\": [1, 2]}, \"AltraVoce\": \"x\"}";
    var st = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(js, AppSettings.JsonOptions)!;
    var di = System.Text.Json.JsonSerializer.Serialize(st, AppSettings.JsonOptions);
    Check("impostazioni: voci sconosciute conservate", st.CacheGiorni == 9 && di.Contains("VoceDiUnaVersioneFutura") && di.Contains("\"AltraVoce\": \"x\""));
    if (OperatingSystem.IsLinux())
    {
        string tmpCfg = Path.Combine(Path.GetTempPath(), "cm-test-cfg-" + Guid.NewGuid().ToString("N"));
        string? vecchio = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", tmpCfg);
        try
        {
            Directory.CreateDirectory(Path.Combine(tmpCfg, "CADASTRAL-MAP"));
            string fp = Path.Combine(tmpCfg, "CADASTRAL-MAP", "impostazioni.json");
            File.WriteAllText(fp, js);
            var a = AppSettings.Load();   // prima copia
            var b = AppSettings.Load();   // seconda copia
            a.CacheGiorni = 3; a.Save();
            b.MostraTaf = false; b.Save(); // non deve riportare CacheGiorni a 9
            var c = AppSettings.Load();
            Check("impostazioni: due copie, si scrivono solo le voci cambiate", c.CacheGiorni == 3 && c.MostraTaf == false && File.ReadAllText(fp).Contains("VoceDiUnaVersioneFutura"),
                $"CacheGiorni {c.CacheGiorni}, MostraTaf {c.MostraTaf}");
            Check("impostazioni: stili di serie una volta sola", c.VociDiSerieProposte != null && c.VociDiSerieProposte.Contains("stile:Bianco e nero"));
        }
        finally { Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", vecchio); try { Directory.Delete(tmpCfg, true); } catch { } }
    }
}

Console.WriteLine("== Originali d'impianto di Capri, origini Cassini, copia offline");
{
    string dirOi = Path.Combine("dati", "originali", "B696");
    for (int up = 0; up < 6 && !Directory.Exists(dirOi); up++) dirOi = Path.Combine("..", dirOi);
    if (Directory.Exists(dirOi))
    {
        var oi4 = OriginaleImpianto.Leggi(Path.Combine(dirOi, "B696_000400.jpg"));
        Check("OI: foglio 4 letto", oi4.Comune == "B696" && oi4.Foglio == 4 && oi4.Larghezza == 8224 && oi4.Altezza == 5592 && oi4.Scala == 2000
            && oi4.ScartoMedio == 0.48 && oi4.Sistema == SistemaOi.CassiniSoldner && oi4.NomeComune == "CAPRI",
            $"{oi4.Larghezza}x{oi4.Altezza} 1:{oi4.Scala} medio {oi4.ScartoMedio} {oi4.Sistema}");
        var (x0, y0) = oi4.AltoSinistra; var (x1, y1) = oi4.BassoDestra;
        // PF12/0040 della TAF: Nord 4829.817, Est 4295.712 → dentro il foglio 4
        Check("OI: PF12/0040 cade nel foglio 4", 4295.712 > x0 && 4295.712 < x1 && 4829.817 < y0 && 4829.817 > y1, $"Est {x0:0}..{x1:0}, Nord {y1:0}..{y0:0}");
        var tutti = Directory.GetFiles(dirOi, "*.jpg").Select(OriginaleImpianto.Leggi).ToList();
        Check("OI: 7 fogli di Capri incorporati", tutti.Count == 7 && tutti.All(o => o.Comune == "B696") && tutti.First(o => o.Foglio == 7).Scala == 1000);
        string tmpOi = Path.Combine(Path.GetTempPath(), "cm-oi-" + Guid.NewGuid().ToString("N"));
        string zipOi = Path.Combine(tmpOi, "prova.zip");
        Directory.CreateDirectory(tmpOi);
        using (var z = System.IO.Compression.ZipFile.Open(zipOi, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var est7 in new[] { ".jpg", ".jgw", ".txt" }) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, Path.Combine(dirOi, "B696_000700" + est7), "B696_000700" + est7);
        var imp = OriginaleImpianto.Importa(zipOi, Path.Combine(tmpOi, "dest"));
        Check("OI: importazione da zip", imp.Count == 1 && imp[0].Foglio == 7 && File.Exists(imp[0].FileImmagine));
        // zip "scomodo": nomi diversi, in una cartella, dentro un altro zip insieme a un CXF e a un estratto PDF
        string interno = Path.Combine(tmpOi, "interno.zip"), esterno = Path.Combine(tmpOi, "download (3).zip");
        using (var z = System.IO.Compression.ZipFile.Open(interno, System.IO.Compression.ZipArchiveMode.Create))
        {
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, Path.Combine(dirOi, "B696_000700.jpg"), "fogli/immagine.JPG");
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, Path.Combine(dirOi, "B696_000700.jgw"), "fogli/georef.jgw");
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, Path.Combine(dirOi, "B696_000700.txt"), "fogli/metadati.txt");
            using (var sw = new StreamWriter(z.CreateEntry("fogli/estratto.pdf").Open())) sw.Write("%PDF-1.4");
            using (var sw = new StreamWriter(z.CreateEntry("B696_000700.cxf").Open())) sw.Write("MAPPA");
            using (var sw = new StreamWriter(z.CreateEntry("solo.jpg").Open())) sw.Write("x");
        }
        using (var z = System.IO.Compression.ZipFile.Open(esterno, System.IO.Compression.ZipArchiveMode.Create))
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, interno, "interno.zip");
        var cont = OriginaleImpianto.Esamina(esterno);
        Check("OI: contenuto dello zip esaminato", cont.Originali == 1 && cont.Cxf == 1 && cont.Pdf == 1 && cont.AltreImmagini == 1, cont.ToString());
        var es2 = OriginaleImpianto.ImportaConAvvisi(esterno, Path.Combine(tmpOi, "dest2"));
        var o7 = es2.Letti.FirstOrDefault();
        Check("OI: zip annidato con nomi diversi", es2.Letti.Count == 1 && o7!.NomeMappa == "B696_000700" && Path.GetFileName(o7.FileImmagine) == "B696_000700.jpg"
            && o7.Comune == "B696" && o7.Foglio == 7 && o7.Scala == 1000 && o7.Ufficio == "NA" && o7.ScartoMedio == 0.17,
            o7 == null ? string.Join(" / ", es2.Avvisi) : $"{o7.NomeMappa} {o7.Comune} {o7.Foglio} 1:{o7.Scala} {o7.Ufficio}");
        Check("OI: avvisi per PDF e immagine senza jgw", es2.Avvisi.Any(a => a.Contains("PDF")) && es2.Avvisi.Any(a => a.Contains("solo.jpg")), string.Join(" / ", es2.Avvisi));
        try { Directory.Delete(tmpOi, true); } catch { }
    }
    else Check("OI: cartella degli originali", false, dirOi);
    var mdSez = OriginaleImpianto.LeggiMetadati(new[] { "Codice Ufficio: GE - Export", "Nome mappa|Comune|Foglio|", "XYZ|SAN PROVA|B|12|A|0|2000|01.01.2020|SI|10|1.2|0.5|0.3|" });
    Check("OI: metadati con sezione e allegato", mdSez is { Sezione: "B", Foglio: 12, Allegato: "A", Scala: 2000, Ufficio: "GE", ScartoMedio: 0.5 }, mdSez?.ToString() ?? "null");

    // Cassini-Soldner: andata e ritorno, e aggancio dall'origine (origine di prova vicino a Capri)
    var orig = OrigineCassini.Leggi("+proj=cass +lat_0=40.55 +lon_0=14.24 +x_0=0 +y_0=0 +ellps=bessel +towgs84=-104.1,-49.1,-9.9,0.971,-2.917,0.714,-11.68 +units=m +no_defs");
    var (ces, cno) = orig.DaEtrf(40.5502, 14.2391);
    var (rla, rlo) = orig.VersoEtrf(ces, cno);
    double dRit = TafPosizioni.Distanza(40.5502, 14.2391, rla, rlo);
    Check("Cassini: andata e ritorno", dRit < 0.001, $"{ces:0.000} {cno:0.000}, ritorno {dRit * 1000:0.000} mm");
    var (fe, fn) = orig.Diretta(40.55, 14.24);
    Check("Cassini: origine in (0,0)", Math.Abs(fe) < 1e-6 && Math.Abs(fn) < 1e-6);
    var agO = orig.Aggancio("prova", "B696", new BBox(14.19, 40.53, 14.27, 40.57), 33);
    var hO = agO.Calcola(33)!;
    var (ue, un) = Crs.ToUtm(33, 40.5502, 14.2391);
    var (pe, pn) = hO.Applica(ue, un);
    double dAg = Math.Sqrt(Math.Pow(pe - ces, 2) + Math.Pow(pn - cno, 2));
    Check("Cassini: aggancio dall'origine (4 parametri) entro 2 cm", dAg < 0.02, $"{dAg * 100:0.00} cm");
    var wkt = OrigineCassini.Leggi("PROJCS[\"x\",GEOGCS[\"y\",DATUM[\"z\",SPHEROID[\"Bessel 1841\",6377397.155,299.1528128],TOWGS84[-104.1,-49.1,-9.9,0.971,-2.917,0.714,-11.68]]],PROJECTION[\"Cassini_Soldner\"],PARAMETER[\"latitude_of_origin\",40.55],PARAMETER[\"central_meridian\",14.24],PARAMETER[\"false_easting\",0],PARAMETER[\"false_northing\",0]]");
    var (we, wn) = wkt.DaEtrf(40.5502, 14.2391);
    Check("Cassini: WKT uguale alla stringa PROJ", Math.Abs(we - ces) < 1e-6 && Math.Abs(wn - cno) < 1e-6);
    var tab = TabellaOrigini.Leggi("CodCata;srtext\nB696;\"+proj=cass +lat_0=40.55 +lon_0=14.24 +ellps=bessel\"\nXX;niente\n");
    Check("Cassini: tabella delle origini", tab.Count == 1 && tab["B696"].Contains("cass"));

    // GML del download massivo: GML 3.1 featureMember in ordine lon lat
    string gml31 = "<wfs:FeatureCollection xmlns:wfs=\"http://www.opengis.net/wfs\" xmlns:gml=\"http://www.opengis.net/gml\" xmlns:ms=\"x\"><gml:featureMember><ms:CadastralParcel gml:id=\"a\"><ms:NATIONALCADASTRALREFERENCE>B696_000400.455</ms:NATIONALCADASTRALREFERENCE><ms:LABEL>455</ms:LABEL><ms:msGeometry><gml:Polygon><gml:exterior><gml:LinearRing><gml:posList>14.24 40.55 14.241 40.55 14.241 40.551 14.24 40.55</gml:posList></gml:LinearRing></gml:exterior></gml:Polygon></ms:msGeometry></ms:CadastralParcel></gml:featureMember></wfs:FeatureCollection>";
    var lib = GmlLibero.Leggi(gml31, false);
    Check("GML libero: 3.1 lon lat", lib.Count == 1 && lib[0].Label == "455" && Math.Abs(lib[0].Polygons[0].Exterior[0].X - 14.24) < 1e-9 && lib[0].Ref?.Foglio == 4);
    string gml32 = gml31.Replace("http://www.opengis.net/gml", "http://www.opengis.net/gml/3.2").Replace("14.24 40.55 14.241 40.55 14.241 40.551 14.24 40.55", "40.55 14.24 40.55 14.241 40.551 14.241 40.55 14.24");
    var lib2 = GmlLibero.Leggi(gml32, false);
    Check("GML libero: lat lon riconosciuto", lib2.Count == 1 && Math.Abs(lib2[0].Polygons[0].Exterior[1].X - 14.241) < 1e-9);

    // copia offline: zip annidati regione → provincia → comune, poi ricerca per area
    string tmpOff = Path.Combine(Path.GetTempPath(), "cm-off-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmpOff);
    byte[] Zip(params (string Nome, byte[] Dati)[] voci)
    {
        using var ms = new MemoryStream();
        using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            foreach (var (n, d) in voci) { using var s2 = z.CreateEntry(n).Open(); s2.Write(d); }
        return ms.ToArray();
    }
    var comuneZip = Zip(("B696_CAPRI_ple.gml", System.Text.Encoding.UTF8.GetBytes(gml31)), ("B696_CAPRI_map.gml", System.Text.Encoding.UTF8.GetBytes("<x/>")));
    var altroZip = Zip(("A024_ALTRO_ple.gml", System.Text.Encoding.UTF8.GetBytes("<x/>")));
    var provZip = Zip(("A024_ALTRO.zip", altroZip), ("B696_CAPRI.zip", comuneZip));
    var regZip = Zip(("AV.zip", Zip(("A000_X.zip", altroZip))), ("NA.zip", provZip));
    using (var rs = new MemoryStream(regZip))
    {
        var est = CatastoOffline.EstraiComune(rs, "B696", "NA", "Napoli");
        Check("Offline: comune estratto dagli zip annidati", est != null && est.Value.Particelle.Contains("B696_000400.455"));
        var off = new CatastoOffline(tmpOff);
        off.Salva("B696", est!.Value.Particelle, null);
        var trov = off.Cerca("CP:CadastralParcel", new BBox(14.2395, 40.5495, 14.2405, 40.5505));
        var fuori = off.Cerca("CP:CadastralParcel", new BBox(15.0, 41.0, 15.1, 41.1));
        Check("Offline: ricerca per area", trov is { Count: 1 } && fuori == null);
        off.SalvaElementi("B696", lib, Array.Empty<CadFeature>());
        var trov2 = new CatastoOffline(tmpOff).Cerca("CP:CadastralParcel", new BBox(14.2395, 40.5495, 14.2405, 40.5505));
        Check("Offline: salvataggio compatto (JSON)", trov2 is { Count: 1 } && trov2[0].Label == "455" && trov2[0].Polygons[0].Exterior.Length == 4);
    }
    try { Directory.Delete(tmpOff, true); } catch { }
}

Console.WriteLine("== Strumenti TAF: monografie online, DIS, CSV, rototraslazione");
{
    Check("Monografie: nome del file", MonografieOnline.NomeFile("B696", "", 4, "", 12) == "B696-0040-12" && MonografieOnline.NomeFile("B696", "", 10, "A", 3) == "B696-010A-03");
    var link = MonografieOnline.Collegamenti("<a href=\"download.php?key=1&amp;fs=2&amp;dir=x&amp;namefile=B696-0040-12\">pdf</a><a href='altro.php'>x</a>");
    Check("Monografie: collegamenti dalla pagina", link.Count == 1 && link["B696-0040-12"].StartsWith("https://www1.agenziaentrate.gov.it/servizi/Monografie/download.php?key=1&fs=2"));
    var jpeg = new byte[] { 0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9 };
    var pdfFinto = System.Text.Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /Type /XObject /Subtype /Image /Width 640 /Height 480 /Filter /DCTDecode /Length 7 >>\nstream\n")
        .Concat(jpeg).Concat(System.Text.Encoding.Latin1.GetBytes("\nendstream\nendobj\n2 0 obj << /Width 20 /Height 20 /Filter /DCTDecode /Length 7 >>\nstream\n")).Concat(jpeg)
        .Concat(System.Text.Encoding.Latin1.GetBytes("\nendstream\n")).ToArray();
    var foto = MonografieOnline.FotoDaPdf(pdfFinto);
    Check("Monografie: foto estratta dal PDF (logo piccolo escluso)", foto.Count == 1 && foto[0].SequenceEqual(jpeg));
    var vera = Directory.Exists("/mnt/user-data/uploads") ? Directory.GetFiles("/mnt/user-data/uploads", "*B696-0040-12*.pdf").FirstOrDefault() : null;
    if (vera != null)
    {
        var fv = MonografieOnline.FotoDaPdf(File.ReadAllBytes(vera));
        Check("Monografie: foto della monografia vera di PF12/0040", fv.Count == 2 && fv.Max(x => x.Length) > 190000, string.Join(",", fv.Select(x => x.Length)));
    }
    string rigaDis = "B696  0004 000012 B696  0004 000019 2009766751" + "        123.456" + "        0.012";
    var dd = Dis.LeggiRiga(rigaDis);
    Check("DIS: riga letta", dd != null && dd.Nome1 == "PF12/0040" && dd.Nome2 == "PF19/0040" && Math.Abs(dd.Distanza - 123.456) < 1e-9 && dd.Sqm == 0.012 && dd.Protocollo == "2009766751",
        dd == null ? "null" : $"{dd.Nome1} {dd.Nome2} {dd.Distanza} {dd.Sqm} {dd.Protocollo}");
    // rototraslazione: rilievo ruotato di 30° e spostato, ritrovato esattamente
    double rad = 30 * Math.PI / 180;
    var veri = new Dictionary<string, (double Est, double Nord)> { ["PF01"] = (1000, 2000), ["PF02"] = (1100, 2050), ["PF03"] = (1040, 2150) };
    var ril = new List<PuntoRilievo>();
    foreach (var (n, (e, no)) in veri.Select(k => (k.Key, k.Value)))
    {
        double x = (e - 1000) * Math.Cos(-rad) - (no - 2000) * Math.Sin(-rad) + 50, y = (e - 1000) * Math.Sin(-rad) + (no - 2000) * Math.Cos(-rad) + 70;
        ril.Add(new PuntoRilievo { Nome = n, X = x, Y = y });
    }
    ril.Add(new PuntoRilievo { Nome = "100", X = 50, Y = 70 });
    var csv = Rototraslazione.LeggiCsv("nome;x;y;z;note\nP1;1,5;2,5;3;prova\nP2;4;5\n");
    Check("Rilievo: CSV letto", csv.Count == 2 && csv[0].X == 1.5 && csv[0].Note == "prova");
    var esito = Rototraslazione.Calcola(ril, veri, false)!;
    var pr100 = esito.Punti.First(p => p.Nome == "100");
    Check("Rilievo: rototraslazione rigida", Math.Abs(esito.Rotazione - 30) < 1e-6 && esito.Sqm < 1e-6 && Math.Abs(pr100.Est!.Value - 1000) < 1e-6 && Math.Abs(pr100.Nord!.Value - 2000) < 1e-6,
        $"rot {esito.Rotazione:0.000000}° sqm {esito.Sqm:0.000000}");
    Check("Rilievo: nome del fiduciale", Rototraslazione.NomeFiduciale("PF12/0040") == (12, 4, "") && Rototraslazione.NomeFiduciale("pf 07") == (7, null, null));
    var csvTaf = TafCsv.Scrivi(new[] { new PosizioneTaf { Punto = new PuntoTaf { Comune = "B696", Foglio = 4, Numero = 12, Nord = 4829.817, Est = 4295.712, Attendibilita = 50 }, Lat = 40.55, Lon = 14.24 } });
    Check("TAF: CSV", csvTaf.Split('\n')[1].StartsWith("PF12/0040;B696;;4;;12;") && csvTaf.Contains("4829.817") && csvTaf.Contains("B696-0040-12.pdf"));
}

Console.WriteLine("== Libretto Pregeo: lettura (dat, PDF), stazioni collegate, scrittura");
{
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    Check("Pregeo: nome PF con il comune", Rototraslazione.NomeFiduciale("PF12/0040/B696") == (12, 4, ""));
    // punti veri nel sistema della prima stazione
    var veri = new Dictionary<string, (double X, double Y, double Z)>
    {
        ["S1"] = (0, 0, 0), ["S2"] = (50, 10, 2), ["A"] = (30, 40, 1), ["B"] = (60, -20, -1), ["C"] = (80, 30, 3), ["PF12/0040/B696"] = (20, -30, 0.5),
    };
    string Oss(string da, string a, double orient, bool alt, double hs)
    {
        var s = veri[da]; var p = veri[a];
        double dx = p.X - s.X, dy = p.Y - s.Y, dr = Math.Sqrt(dx * dx + dy * dy);
        double az = (((-Math.Atan2(dy, dx) * 200 / Math.PI - orient) % 400) + 400) % 400;
        if (!alt) return $"2|{a}|{az.ToString("0.00000", inv)}|{dr.ToString("0.0000", inv)}|nota|";
        double dz = p.Z - (s.Z + hs) + 1.3, di = Math.Sqrt(dr * dr + dz * dz), zen = Math.Atan2(dr, dz) * 200 / Math.PI;
        return $"2|{a}|{az.ToString("0.00000", inv)}|{zen.ToString("0.00000", inv)}|{di.ToString("0.0000", inv)}|1.300|nota|";
    }
    var lib = new List<string>
    {
        "0|03/12/2026||B696|4|100|prova|||",
        "1|S1|1.500||", Oss("S1", "S2", 0, true, 1.5), Oss("S1", "A", 0, true, 1.5), Oss("S1", "B", 0, true, 1.5), Oss("S1", "PF12/0040/B696", 0, true, 1.5),
        "1|S2|1.450||", Oss("S2", "S1", 137.25, false, 0), Oss("S2", "A", 137.25, false, 0), Oss("S2", "C", 137.25, false, 0),
        "4|S1|S2|", "5|D|25.000|3.000|squadro|",
        "6|RELAZIONE TECNICA|", "2|X|1|2|3|",
    };
    var esP = Pregeo.Calcola(Pregeo.Righe(System.Text.Encoding.UTF8.GetBytes(string.Join("\r\n", lib)))!);
    var pC = esP.Punti.FirstOrDefault(p => p.Nome == "C"); var pB = esP.Punti.FirstOrDefault(p => p.Nome == "B"); var pD = esP.Punti.FirstOrDefault(p => p.Nome == "D");
    Check("Pregeo: due stazioni collegate", esP.Stazioni == 2 && pC != null && Math.Abs(pC.X - 80) < 0.002 && Math.Abs(pC.Y - 30) < 0.002 && !esP.Punti.Any(p => p.Nome == "X"),
        pC == null ? string.Join(";", esP.Avvisi) : $"C {pC.X:0.000} {pC.Y:0.000}");
    Check("Pregeo: quota dalla zenitale", pB?.Z != null && Math.Abs(pB.Z.Value - (-1)) < 0.002, pB?.Z?.ToString() ?? "null");
    // D: ascissa 25 lungo S1→S2, ordinata 3 a destra
    double l = Math.Sqrt(50 * 50 + 10 * 10), ux = 50 / l, uy = 10 / l;
    Check("Pregeo: allineamento e squadro", pD != null && Math.Abs(pD.X - (ux * 25 + uy * 3)) < 0.002 && Math.Abs(pD.Y - (uy * 25 - ux * 3)) < 0.002);
    // PDF con il libretto in un'annotazione, in chiaro e compresso
    string corpo = "[TAG1000]" + string.Join("<nr>", lib).Replace("(", "\\(") + "[/TAG1000]";
    var pdf1 = System.Text.Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /Type /Annot /Subtype /Text /Contents (" + corpo + ") >>\nendobj\n");
    var zms = new MemoryStream();
    using (var z = new System.IO.Compression.ZLibStream(zms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(System.Text.Encoding.Latin1.GetBytes("<< /Contents (" + corpo + ") >>"));
    var pdf2 = System.Text.Encoding.Latin1.GetBytes("%PDF-1.5\n2 0 obj << /Type /ObjStm /Filter /FlateDecode >>\nstream\n").Concat(zms.ToArray()).Concat(System.Text.Encoding.Latin1.GetBytes("\nendstream\nendobj\n")).ToArray();
    var r1 = Pregeo.Righe(pdf1); var r2 = Pregeo.Righe(pdf2);
    Check("Pregeo: libretto dal PDF", r1 != null && r2 != null && r1.Count == lib.Count - 2 && r2.SequenceEqual(r1) && r1[1] == "1|S1|1.500||", r1 == null ? "null" : r1.Count.ToString());
    Check("Pregeo: PDF senza libretto", Pregeo.Righe(System.Text.Encoding.Latin1.GetBytes("%PDF-1.4\nniente\n")) == null);
    // scrittura e rilettura
    var punti = esP.Punti.Where(p => p.Nome is "S1" or "A" or "B" or "C").ToList();
    var dat = Pregeo.Scrivi(punti, "S1", "B696", "4", "100", "Rossi Mario", new DateTime(2026, 12, 3));
    var esR = Pregeo.Calcola(Pregeo.Righe(System.Text.Encoding.UTF8.GetBytes(dat))!);
    bool uguali = punti.All(p => esR.Punti.FirstOrDefault(q => q.Nome == p.Nome) is PuntoRilievo q && Math.Abs(q.X - p.X) < 0.002 && Math.Abs(q.Y - p.Y) < 0.002);
    Check("Pregeo: scritto e riletto", dat.StartsWith("0|03/12/2026||B696|4|100|Rossi Mario|") && uguali, dat.Split('\n')[2]);
}

Console.WriteLine("== Frazionamento");
{
    var ret = new List<PointD[]> { new[] { new PointD(0, 0), new PointD(100, 0), new PointD(100, 50), new PointD(0, 50) } };
    var f4 = Frazionamento.Calcola(ret, new PointD(0, 0), new PointD(0, 50), Frazionamento.PartiUguali(ret, 4));
    Check("Frazionamento: rettangolo in 4 parti uguali", f4.Tagli.Count == 3 && f4.Tagli.Select(t => t.Segmenti[0].A.X).Zip(new[] { 25.0, 50, 75 }).All(z => Math.Abs(z.First - z.Second) < 1e-4)
        && f4.Parti.All(p => Math.Abs(p.Area - 1250) < 1e-3) && Math.Abs(f4.Tagli[0].Lunghezza - 50) < 1e-6,
        string.Join(" ", f4.Tagli.Select(t => t.Segmenti[0].A.X.ToString("0.000"))));
    // linea tracciata dall'altra parte: si parte da x = 100
    var fd = Frazionamento.Calcola(ret, new PointD(100, 0), new PointD(100, 50), new[] { 1000.0 });
    Check("Frazionamento: si parte dal lato della linea", Math.Abs(fd.Tagli[0].Segmenti[0].A.X - 80) < 1e-4 && Math.Abs(fd.Parti[0].Area - 1000) < 1e-3 && Math.Abs(fd.Parti[1].Area - 4000) < 1e-3);
    // forma a L (concava) con un foro: aree assegnate rispettate, taglio in due tratti
    var elle = new List<PointD[]>
    {
        new[] { new PointD(0, 0), new PointD(60, 0), new PointD(60, 20), new PointD(20, 20), new PointD(20, 60), new PointD(0, 60) },
        new[] { new PointD(5, 5), new PointD(10, 5), new PointD(10, 10), new PointD(5, 10) },
    };
    double tot = Frazionamento.Area(elle);
    var fl = Frazionamento.Calcola(elle, new PointD(0, 0), new PointD(60, 0), new[] { 500.0, 700 });
    Check("Frazionamento: forma a L con foro", Math.Abs(tot - (60 * 20 + 20 * 40 - 25)) < 1e-9 && Math.Abs(fl.Parti[0].Area - 500) < 1e-3 && Math.Abs(fl.Parti[1].Area - 700) < 1e-3
        && Math.Abs(fl.Parti.Sum(p => p.Area) - tot) < 1e-3 && fl.Tagli.All(t => t.Segmenti.Count >= 1),
        string.Join(" ", fl.Parti.Select(p => p.Area.ToString("0.000"))));
    // taglio orizzontale y≈ 25.6 nella L: un solo tratto da x=0 a 20
    bool errore = false; try { Frazionamento.Calcola(ret, new PointD(0, 0), new PointD(0, 50), new[] { 6000.0 }); } catch (ArgumentException) { errore = true; }
    Check("Frazionamento: superficie troppo grande rifiutata", errore);
    // dividente per lo spigolo (0,0) che stacca 1000 m² dal rettangolo 100x50: retta verso (40,50) (triangolo 0,0-40,50-0,50 = 1000)
    var fp = Frazionamento.PerPunto(ret, new PointD(0, 0), new PointD(45, 50), 1000);
    var sg = fp.Tagli[0].Segmenti[0];
    var fine = Math.Abs(sg.A.X) + Math.Abs(sg.A.Y) < 1e-6 ? sg.B : sg.A;
    Check("Frazionamento per un punto", fp.Parti.Any(p => Math.Abs(p.Area - 1000) < 0.01) && Math.Abs(fine.X - 40) < 0.01 && Math.Abs(fine.Y - 50) < 0.01, $"{fine.X:0.000} {fine.Y:0.000} " + string.Join("/", fp.Parti.Select(p => p.Area.ToString("0.00"))));
    // fascia di 4 m lungo il lato in basso
    var ff = Frazionamento.Fascia(ret, new PointD(0, 0), new PointD(100, 0), 4);
    Check("Frazionamento: fascia lungo un lato", Math.Abs(ff.Parti[0].Area - 400) < 1e-6 && Math.Abs(ff.Tagli[0].Segmenti[0].A.Y - 4) < 1e-9);
    var lato = Frazionamento.LatoVicino(ret, new PointD(101, 20));
    Check("Frazionamento: lato più vicino", Math.Abs(lato.A.X - 100) < 1e-9 && Math.Abs(lato.B.X - 100) < 1e-9);
}

Console.WriteLine("== Aggancio automatico degli originali");
{
    var rnd = new Random(7);
    var vero = new RegistrazioneOi.Similitudine(1.0003, 0.8 * Math.PI / 180, 431250.0, 4489700.0);
    // particelle: griglia irregolare 12x10 di lotti in un foglio di circa 1200 x 1000 m (coordinate catastali)
    var xs = new List<double> { 0 }; while (xs[^1] < 1200) xs.Add(xs[^1] + 60 + rnd.NextDouble() * 80);
    var ys = new List<double> { 0 }; while (ys[^1] < 1000) ys.Add(ys[^1] + 50 + rnd.NextDouble() * 90);
    var latiCs = new List<(PointD A, PointD B)>();
    for (int i = 0; i < xs.Count; i++) latiCs.Add((new PointD(xs[i], 0), new PointD(xs[i] + (rnd.NextDouble() - 0.5) * 40, ys[^1])));
    for (int j = 0; j < ys.Count; j++) latiCs.Add((new PointD(0, ys[j]), new PointD(xs[^1], ys[j] + (rnd.NextDouble() - 0.5) * 40)));
    for (int k = 0; k < 40; k++) { double x = rnd.NextDouble() * 1100, y = rnd.NextDouble() * 900; latiCs.Add((new PointD(x, y), new PointD(x + 30 + rnd.NextDouble() * 40, y + 25))); }
    var latiUtm = latiCs.Select(l => { var a = vero.Applica(l.A.X, l.A.Y); var b = vero.Applica(l.B.X, l.B.Y); return (new PointD(a.E, a.N), new PointD(b.E, b.N)); }).ToList();
    // originale: 75% dei lati (gli altri sono cambiati), rumore di disegno 0,3 m, scritte e retini sparsi
    double G() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
    var tratti = new List<PointD>();
    foreach (var (a, b) in latiCs.Where(_ => rnd.NextDouble() < 0.75))
    {
        double len = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
        for (double t = 0; t < len; t += 1.0) tratti.Add(new PointD(a.X + (b.X - a.X) * t / len + G() * 0.3, a.Y + (b.Y - a.Y) * t / len + G() * 0.3));
    }
    int disturbo = tratti.Count / 3;
    for (int k = 0; k < disturbo; k++) tratti.Add(new PointD(-150 + rnd.NextDouble() * 1500, -120 + rnd.NextDouble() * 1250));
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var esA = RegistrazioneOi.Allinea(tratti, latiUtm);
    sw.Stop();
    double errMax = 0;
    if (esA != null)
        foreach (var (x, y) in new[] { (0.0, 0.0), (1200.0, 0.0), (0.0, 1000.0), (1200.0, 1000.0) })
        {
            var a = vero.Applica(x, y); var b = esA.T.Applica(x, y);
            errMax = Math.Max(errMax, Math.Sqrt(Math.Pow(a.E - b.E, 2) + Math.Pow(a.N - b.N, 2)));
        }
    Check("Aggancio OI: posizione ritrovata", esA != null && esA.Affidabile && errMax < 0.5,
        esA == null ? "null" : $"errore max {errMax:0.000} m, coincidenti {esA.Coincidenti:P0}, contrasto {esA.Contrasto:0.00}, {sw.ElapsedMilliseconds} ms");
    var fissi = esA!.Fissi(33, new PointD(600, 500));
    var ag = new AggancioCassini { Fissi = fissi };
    var hOi = ag.Calcola(33)!; var u = vero.Applica(300, 400); var (cy, cx) = hOi.Applica(u.E, u.N);
    Check("Aggancio OI: parametri per l'aggancio del comune", Math.Abs(cy - 300) < 0.5 && Math.Abs(cx - 400) < 0.5, $"{cy:0.000} {cx:0.000}");
    // tratti che non c'entrano: non deve dichiararlo affidabile
    var acaso = Enumerable.Range(0, 20000).Select(_ => new PointD(rnd.NextDouble() * 1200, rnd.NextDouble() * 1000)).ToList();
    var esN = RegistrazioneOi.Allinea(acaso, latiUtm);
    Check("Aggancio OI: nessun falso positivo", esN == null || !esN.Affidabile, esN == null ? "null" : $"coincidenti {esN.Coincidenti:P0}, contrasto {esN.Contrasto:0.00}");
}

Console.WriteLine("== Rilievo DXF e punti triplici");
{
    // DXF scritto a mano: polilinea chiusa con un arco, linea, punto, testo, blocco con attributo
    string dxf = string.Join("\n", new[]
    {
        "0","SECTION","2","BLOCKS",
        "0","BLOCK","8","0","2","PUNTO","70","2","10","0","20","0",
        "0","LINE","8","0","10","-0.5","20","0","11","0.5","21","0",
        "0","ENDBLK",
        "0","ENDSEC",
        "0","SECTION","2","ENTITIES",
        "0","LWPOLYLINE","8","CONFINI","90","4","70","1",
        "10","0","20","0","10","10","20","0","42","1","10","10","20","10","10","0","20","10",
        "0","LINE","8","DIVIDENTE","10","5","20","0","11","5","21","10",
        "0","POINT","8","PUNTI","10","2.5","20","2.5","30","12.34",
        "0","TEXT","8","QUOTE","10","3","20","3","40","0.5","1","12.34","50","0",
        "0","INSERT","8","PUNTI","2","PUNTO","66","1","10","7","20","7","41","1","42","1","50","90",
        "0","ATTRIB","8","PUNTI","10","7.2","20","7.2","40","0.4","1","P101","2","NOME",
        "0","SEQEND",
        "0","ENDSEC","0","EOF", ""
    });
    var dis = DxfLettore.Leggi(System.Text.Encoding.ASCII.GetBytes(dxf));
    var poly = dis.Linee.FirstOrDefault(l => l.Layer == "CONFINI");
    // l'arco (semicerchio, bulge 1) tra (10,0) e (10,10) sporge fino a x = 15
    Check("DXF: polilinea con arco", poly != null && poly.Chiusa && poly.Punti.Count > 6 && Math.Abs(poly.Punti.Max(p => p.X) - 15) < 0.1, poly == null ? "null" : $"{poly.Punti.Count} vertici, x max {poly.Punti.Max(p => p.X):0.00}");
    var ins = dis.Punti.FirstOrDefault(p => p.Nome == "P101");
    var simbolo = dis.Linee.FirstOrDefault(l => l.Layer == "PUNTI");
    Check("DXF: blocco con attributo esploso e ruotato", ins != null && Math.Abs(ins.P.X - 7) < 1e-9 && simbolo != null && Math.Abs(simbolo.Punti[0].X - 7) < 1e-9 && Math.Abs(simbolo.Punti[0].Y - 6.5) < 1e-9,
        simbolo == null ? "senza simbolo" : $"{simbolo.Punti[0].X:0.00} {simbolo.Punti[0].Y:0.00}");
    Check("DXF: punti, testi e linee", dis.Punti.Any(p => p.Layer == "PUNTI" && Math.Abs(p.Z - 12.34) < 1e-9) && dis.Testi.Any(t => t.Valore == "12.34") && dis.Testi.Any(t => t.Valore == "P101")
        && dis.Linee.Any(l => l.Layer == "DIVIDENTE"), $"{dis.Linee.Count} linee, {dis.Punti.Count} punti, {dis.Testi.Count} testi");
    // DXF scritto dal programma (versioni diverse) e riletto
    foreach (var v in DxfWriter.Versioni.Take(2))
    {
        var wd = new DxfWriter(v.Id);
        wd.AddLayer("PROVA", "#FF0000", 0.25, false);
        wd.AddPolyline("PROVA", new List<(double, double)> { (100, 200), (130, 200), (130, 240) }, true);
        wd.AddText("PROVA", 110, 210, 1, "ciao");
        var ms = new MemoryStream(); wd.Save(ms);
        var r = DxfLettore.Leggi(ms.ToArray());
        Check($"DXF {v.Id} riletto", r.Linee.Any(l => l.Chiusa && l.Punti.Count == 3 && l.Punti[2].Y == 240) && r.Testi.Any(t => t.Valore == "ciao"), $"{r.Linee.Count} linee, {r.Testi.Count} testi");
    }
    // disegno con rilievo locale e mappa altrove: i layer della mappa restano fuori; fiduciali riconosciuti dai testi
    var mix = new DisegnoDxf();
    for (int i = 0; i < 20; i++) mix.Punti.Add(new("PUNTI", new PointD(i * 5, i * 3), 0, ""));
    mix.Linee.Add(new("STAZ-PF", new() { new PointD(0, 0), new PointD(-7.63, -68.09) }, false));
    mix.Testi.Add(new("SF100", new PointD(-7.6, -68.07), 1, "PF24/0020/B696", 0));
    mix.Testi.Add(new("SF100", new PointD(66.26, 127.69), 1, "PF12/0020/B696", 0));
    mix.Linee.Add(new("PARTICELLE", new() { new PointD(1800, -200), new PointD(3300, 500) }, false));
    var lr = mix.LayerDelRilievo();
    var fid = mix.Fiduciali();
    Check("DXF: layer del rilievo e fiduciali nei testi", lr.Contains("PUNTI") && lr.Contains("STAZ-PF") && !lr.Contains("PARTICELLE") && fid.Count == 2
        && Math.Abs(fid[0].P.X + 7.63) < 1e-9 && Math.Abs(fid[0].P.Y + 68.09) < 1e-9 && mix.Filtra(lr.Contains).Linee.Count == 1,
        string.Join(",", lr) + " / " + string.Join(",", fid.Select(f => f.Nome)));
    bool dwg = false; try { DxfLettore.Leggi(System.Text.Encoding.ASCII.GetBytes("AC1027xxxxxxxx")); } catch (InvalidDataException) { dwg = true; }
    Check("DXF: DWG riconosciuto e rifiutato", dwg);

    // quattro particelle a griglia 2x2: il centro è un punto quadruplo, i medi dei lati esterni sono doppi
    PointD[] Q(double x, double y) => new[] { new PointD(x, y), new PointD(x + 10, y), new PointD(x + 10, y + 10), new PointD(x, y + 10) };
    var parts = new List<(string, IEnumerable<PointD[]>)> { ("1", new[] { Q(0, 0) }), ("2", new[] { Q(10, 0) }), ("3", new[] { Q(0, 10.01) }), ("4", new[] { Q(10, 10) }) };
    var vt = PuntiTriplici.Calcola(parts);
    var centro = vt.OrderBy(v => Math.Abs(v.P.X - 10) + Math.Abs(v.P.Y - 10)).First();
    var medio = vt.OrderBy(v => Math.Abs(v.P.X - 10) + Math.Abs(v.P.Y)).First();
    // vertice tra due particelle e una strada: conta come triplice; spigolo esterno della griglia (una particella e il vuoto) no
    var conStrada = PuntiTriplici.Calcola(new List<(string, IEnumerable<PointD[]>)> { ("1", new[] { Q(0, 0) }), ("2", new[] { Q(10, 0) }) });
    var vs = conStrada.OrderBy(v => Math.Abs(v.P.X - 10) + Math.Abs(v.P.Y - 10)).First();
    var angolo = conStrada.OrderBy(v => Math.Abs(v.P.X) + Math.Abs(v.P.Y)).First();
    Check("Punti triplici con strada", vs.Particelle == 2 && vs.Vuoto && vs.Triplice && angolo.Vuoto && !angolo.Triplice && !centro.Vuoto, $"{vs.Particelle} {vs.Vuoto} / {angolo.Particelle} {angolo.Vuoto}");
    Check("Punti triplici", centro.Particelle == 4 && centro.Triplice && medio.Particelle == 2 && medio.Vuoto, $"centro {centro.Particelle}, medio {medio.Particelle}, {vt.Count} vertici");

    // orientamento con tre punti di appoggio
    var appoggi = new List<PuntoRilievo> { new() { Nome = "1", X = 0, Y = 0 }, new() { Nome = "2", X = 50, Y = 0 }, new() { Nome = "3", X = 0, Y = 40 } };
    double rr = 30 * Math.PI / 180;
    var doppi = appoggi.ToDictionary(p => p.Nome, p => (Est: 1000 + p.X * Math.Cos(rr) - p.Y * Math.Sin(rr), Nord: 2000 + p.X * Math.Sin(rr) + p.Y * Math.Cos(rr)));
    var esR = Rototraslazione.Calcola(appoggi, doppi, false)!;
    var (ae, an) = Rototraslazione.Applica(esR, 20, 20);
    Check("Orientamento su tre punti", Math.Abs(ae - (1000 + 20 * Math.Cos(rr) - 20 * Math.Sin(rr))) < 1e-6 && Math.Abs(an - (2000 + 20 * Math.Sin(rr) + 20 * Math.Cos(rr))) < 1e-6 && esR.Sqm < 1e-6);
}

Console.WriteLine("== Controllo fiduciali del rilievo");
{
    var tafC = new List<PuntoTaf>
    {
        new() { Comune = "B696", Foglio = 4, Allegato = "", Numero = 12, Est = 1000, Nord = 2000 },
        new() { Comune = "B696", Foglio = 4, Allegato = "", Numero = 13, Est = 1300, Nord = 2400 },
        new() { Comune = "B696", Foglio = 5, Allegato = "", Numero = 1, Est = 900, Nord = 2600 },
    };
    // rilievo in coordinate locali (ruotato): PF12-PF13 = 500 m; PF01/0050 spostato di 2 m rispetto alla TAF
    double ang = 0.7, c0 = Math.Cos(ang), s0 = Math.Sin(ang);
    PuntoRilievo R(string n, double e, double nn) => new() { Nome = n, X = c0 * e - s0 * nn, Y = s0 * e + c0 * nn };
    var ril = new List<PuntoRilievo> { R("PF12/0040/B696", 0, 0), R("PF13", 300, 400), R("PF01/0050", -100 + 2, 600), R("PF99/0040", 5, 5), R("S1", 10, 10) };
    var disC = new List<DistanzaDis> { new("B696", 4, "", 13, "B696", 4, "", 12, "X", 500.05, 0.03) };
    var cf = ControlloFiduciali.Confronta(ril, tafC, disC, "B696", 4);
    var c1213 = cf.Coppie.First(c => c.Pf1 == "PF12/0040" && c.Pf2 == "PF13/0040");
    var c1201 = cf.Coppie.First(c => c.Pf2 == "PF01/0050" && c.Pf1 == "PF12/0040");
    Check("Fiduciali: distanza misurata, TAF e DIS", Math.Abs(c1213.Misurata - 500) < 1e-6 && Math.Abs(c1213.DiffTaf!.Value) < 1e-6 && Math.Abs(c1213.DiffDis!.Value + 0.05) < 1e-6
        && Math.Abs(c1201.DiffTaf!.Value) > 0.3 && c1201.Dis == null && cf.NonInTaf.Contains("PF99/0040") && cf.Fiduciali.Count == 4,
        $"{c1213.DiffDis:0.000} {c1201.DiffTaf:0.000} non in TAF: {string.Join(",", cf.NonInTaf)}");
}

Console.WriteLine("== Pregeo: GNSS, contorni, estratto di mappa; UTM su valori noti");
{
    (double X, double Y, double Z) Geo(double la, double lo, double h)
    {
        double a = 6378137.0, f = 1 / 298.257222101, e2 = f * (2 - f), p1 = la * Math.PI / 180, l1 = lo * Math.PI / 180;
        double nn = a / Math.Sqrt(1 - e2 * Math.Sin(p1) * Math.Sin(p1));
        return ((nn + h) * Math.Cos(p1) * Math.Cos(l1), (nn + h) * Math.Cos(p1) * Math.Sin(l1), (nn * (1 - e2) + h) * Math.Sin(p1));
    }
    var g0 = Geo(40.55, 14.24, 150);
    var (gla, glo, gh) = Pregeo.DaGeocentriche(g0.X, g0.Y, g0.Z);
    Check("GNSS: da geocentriche a geografiche", Math.Abs(gla - 40.55) < 1e-9 && Math.Abs(glo - 14.24) < 1e-9 && Math.Abs(gh - 150) < 1e-4, $"{gla} {glo} {gh}");
    // riferimento a qualche km; due punti a 100 m uno dall'altro sullo stesso parallelo (circa)
    var rf = Geo(40.60, 14.30, 50); var pa = Geo(40.55, 14.24, 150); var pb = Geo(40.55, 14.24 + 100 / (111320 * Math.Cos(40.55 * Math.PI / 180)), 151.5);
    string D((double X, double Y, double Z) p) => string.Create(CultureInfo.InvariantCulture, $"{p.X - rf.X:0.0000},{p.Y - rf.Y:0.0000},{p.Z - rf.Z:0.0000}");
    var libG = new[]
    {
        string.Create(CultureInfo.InvariantCulture, $"1|10000|{rf.X:0.0000},{rf.Y:0.0000},{rf.Z:0.0000}|0|REF|"),
        $"2|100|{D(pa)}|0.01|0.01|0|VRS|",
        $"2|101|{D(pb)}|0.01|0.01|0|spigolo|",
    };
    var esG = Pregeo.Calcola(libG);
    var q0 = esG.Punti.First(p => p.Nome == "100"); var q1 = esG.Punti.First(p => p.Nome == "101");
    double dG = Math.Sqrt(Math.Pow(q1.X - q0.X, 2) + Math.Pow(q1.Y - q0.Y, 2));
    Check("GNSS: libretto con baseline", esG.Punti.Count == 2 && Math.Abs(dG - 100) < 0.2 && Math.Abs(q1.X - q0.X) > 99 && esG.Geografiche.Count == 2
        && Math.Abs(esG.Geografiche["100"].Lat - 40.55) < 1e-7 && Math.Abs((q1.Z - q0.Z)!.Value - 1.5) < 0.01, $"d {dG:0.000} {string.Join(";", esG.Avvisi)}");
    var cont = Pregeo.Contorni(new[] { "7|5|1|2|3|NC|", "7|0|4|1|", "7|3|10|11|12|RT|212|" });
    Check("Pregeo: contorni della riga 7", cont.Count == 2 && cont[0].Vertici.SequenceEqual(new[] { "1", "2", "3", "4", "1" }) && cont[0].Linea == "NC"
        && cont[1].Linea == "RT" && cont[1].Altri.SequenceEqual(new[] { "212" }), string.Join(" / ", cont.Select(c => string.Join(",", c.Vertici) + " " + c.Linea)));
    var emp = Pregeo.LeggiEstratto(new[] { "6|PFCART|PF01/0040/B696|1000.10|2000.20|", "6|ZONA DEL RILIEVO: B|", "8|PF01/0040/B696|1000.00|2000.00|", "8|12%|1010|2010|" });
    Check("Pregeo: estratto di mappa", emp.Fiduciali.Count == 1 && emp.Fiduciali[0].Nord == 1000 && emp.Fiduciali[0].Est == 2000 && emp.Vertici.Count == 1
        && emp.FiducialiCartografici.Count == 1 && emp.Righe6.Count == 2);
    // valori noti (dai test della libreria Python "utm" di Tobias Bieniek, MIT), emisfero nord, tolleranza 1 m
    var noti = new[] { (50.77535, 6.08389, 294409.0, 5628898.0, 32), (40.71435, -74.00597, 583960.0, 4507523.0, 18), (60.38952, 5.320675, 297264.0, 6700454.0, 32),
        (64.83778, -147.71639, 466013.0, 7190568.0, 6), (56.79680, -5.00601, 377486.0, 6296562.0, 30) };
    bool utmOk = noti.All(v => { var (e, n) = CadastralMap.Core.Geo.Crs.ToUtm(v.Item5, v.Item1, v.Item2); return Math.Abs(e - v.Item3) < 1 && Math.Abs(n - v.Item4) < 1; });
    Check("UTM: valori noti", utmOk);
}

Console.WriteLine("== Geoide (PGM di GeographicLib)");
{
    // grigliato sintetico a 1°: N = lat + lon/10 (m), Offset -100, Scale 0.01
    int gw = 360, gh0 = 181;
    var ms = new MemoryStream();
    var head = System.Text.Encoding.ASCII.GetBytes($"P5\n# Offset -100\n# Scale 0.01\n{gw} {gh0}\n65535\n");
    ms.Write(head);
    for (int r = 0; r < gh0; r++) for (int c = 0; c < gw; c++)
    {
        double lat = 90 - r, lon = c > 180 ? c - 360 : c, n = lat + lon / 10;
        int v = (int)Math.Round((n + 100) / 0.01);
        ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)(v & 255));
    }
    ms.Position = 0;
    var geo = Geoide.DaPgm(ms, "prova", Geoide.Italia);
    var nIt = geo.Ondulazione(40.55, 14.24);
    var salv = new MemoryStream(); geo.Salva(salv); salv.Position = 0; var geo2 = Geoide.Leggi(salv);
    Check("Geoide: ritaglio e interpolazione", nIt != null && Math.Abs(nIt.Value - (40.55 + 1.424)) < 0.01 && geo.Ondulazione(10, 10) == null
        && geo2.Ondulazione(40.55, 14.24) is double n2 && Math.Abs(n2 - nIt.Value) < 1e-5 && geo.Colonne < 30, $"{nIt} colonne {geo.Colonne}");
}

Console.WriteLine("== MGRS");
{
    // valori dei test di proj4js/mgrs (MIT)
    var pm = Mgrs.Leggi("33UXP04");
    var m1 = Mgrs.Da(48.24949, 16.41450); var m2 = Mgrs.Da(36.2361322, -115.0820944); var m3 = Mgrs.Da(83.62778, -32.66433, 3);
    var mCapri = Mgrs.Da(40.5506, 14.2426); var back = Mgrs.Leggi(mCapri);
    Check("MGRS: andata e ritorno", pm is { } q && Math.Abs(q.Lat - 48.24949) < 1e-4 && Math.Abs(q.Lon - 16.41450) < 1e-4 && m1 == "33UXP0500444997" && m2 == "11SPA7234911844"
        && m3 == "25XEN041865" && Mgrs.Da(48.24949, 16.41450, 0) == "33UXP" && back is { } b && Math.Abs(b.Lat - 40.5506) < 2e-5 && Math.Abs(b.Lon - 14.2426) < 2e-5,
        $"{pm} {m1} {m2} {m3} {mCapri}");
}

Console.WriteLine("== DEM (ASC, HGT, GeoTIFF), profilo e curve");
{
    // ASC in UTM 32: piano inclinato z = 100 + 0.1*(E - 400000)
    var sbA = new System.Text.StringBuilder("ncols 5\nnrows 4\nxllcorner 400000\nyllcorner 4500000\ncellsize 10\nNODATA_value -9999\n");
    for (int r = 0; r < 4; r++) { for (int c = 0; c < 5; c++) sbA.Append((r == 3 && c == 4 ? "-9999" : (100 + 0.1 * (c * 10 + 5)).ToString(CultureInfo.InvariantCulture)) + " "); sbA.Append('\n'); }
    var asc = Dem.Leggi(System.Text.Encoding.ASCII.GetBytes(sbA.ToString()), "w50555_s10.asc");
    var (laA, loA) = Crs.FromUtm(32, 400020, 4500020);
    Check("DEM: ESRI ASCII (TINITALY)", asc.ZonaUtm == 32 && asc.Quota(laA, loA) is double qa && Math.Abs(qa - 102) < 1e-3 && asc.Riferimento == RiferimentoQuote.OrtometricaItalia, $"{asc.Quota(laA, loA)}");
    // HGT 3x3 (passo 0.5°): z = riga*10 + colonna
    var hb = new byte[18];
    for (int i = 0; i < 9; i++) { short v = (short)((i / 3) * 10 + i % 3); hb[i * 2] = (byte)(v >> 8); hb[i * 2 + 1] = (byte)v; }
    var hgt = Dem.Leggi(hb, "N40E014.hgt");
    Check("DEM: SRTM .hgt", hgt.Quota(41, 14) is double q1 && Math.Abs(q1) < 1e-6 && hgt.Quota(40.25, 14.75) is double q2 && Math.Abs(q2 - 16.5) < 1e-6 && hgt.Riferimento == RiferimentoQuote.Egm96, $"{hgt.Quota(41, 14)} {hgt.Quota(40.25, 14.75)}");
    // GeoTIFF scritto qui: float32, strisce, con e senza Deflate e predittore 3; geografico (EPSG 4326)
    byte[] Tiff(int comp, int pred, int epsgGeo, int epsgProj, double x0, double y0, double px, float[] z, int w, int h)
    {
        byte[] dati = new byte[z.Length * 4];
        for (int i = 0; i < z.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(dati.AsSpan(i * 4), z[i]);
        if (pred == 3)
        {
            var o = new byte[dati.Length];
            for (int r = 0; r < h; r++)
            {
                for (int c = 0; c < w; c++) for (int b = 0; b < 4; b++) o[r * w * 4 + b * w + c] = dati[r * w * 4 + c * 4 + (3 - b)];
                for (int i = w * 4 - 1; i > 0; i--) o[r * w * 4 + i] = (byte)(o[r * w * 4 + i] - o[r * w * 4 + i - 1]);
            }
            dati = o;
        }
        if (comp == 8)
        {
            var ms2 = new MemoryStream();
            using (var zz = new System.IO.Compression.ZLibStream(ms2, System.IO.Compression.CompressionLevel.Optimal, true)) zz.Write(dati);
            dati = ms2.ToArray();
        }
        var f = new MemoryStream(); var bw = new BinaryWriter(f);
        bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42); bw.Write(8u);
        var tags = new List<(ushort Id, ushort Tipo, uint N, byte[] Val)>();
        byte[] U16(params ushort[] v) { var b = new byte[v.Length * 2]; for (int i = 0; i < v.Length; i++) BitConverter.GetBytes(v[i]).CopyTo(b, i * 2); return b; }
        byte[] U32(params uint[] v) { var b = new byte[v.Length * 4]; for (int i = 0; i < v.Length; i++) BitConverter.GetBytes(v[i]).CopyTo(b, i * 4); return b; }
        byte[] D(params double[] v) { var b = new byte[v.Length * 8]; for (int i = 0; i < v.Length; i++) BitConverter.GetBytes(v[i]).CopyTo(b, i * 8); return b; }
        var gk = epsgProj != 0 ? U16(1, 1, 0, 2, 1024, 0, 1, 1, 3072, 0, 1, (ushort)epsgProj) : U16(1, 1, 0, 2, 1024, 0, 1, 2, 2048, 0, 1, (ushort)epsgGeo);
        tags.Add((256, 4, 1, U32((uint)w))); tags.Add((257, 4, 1, U32((uint)h))); tags.Add((258, 3, 1, U16(32))); tags.Add((259, 3, 1, U16((ushort)comp)));
        tags.Add((273, 4, 1, U32(0))); tags.Add((277, 3, 1, U16(1))); tags.Add((278, 4, 1, U32((uint)h))); tags.Add((279, 4, 1, U32((uint)dati.Length)));
        tags.Add((317, 3, 1, U16((ushort)pred))); tags.Add((339, 3, 1, U16(3)));
        tags.Add((33550, 12, 3, D(px, px, 0))); tags.Add((33922, 12, 6, D(0, 0, 0, x0, y0, 0))); tags.Add((34735, 3, (uint)(gk.Length / 2), gk));
        tags.Sort((a, b) => a.Id.CompareTo(b.Id));
        long ifdLen = 2 + tags.Count * 12 + 4;
        long extra = 8 + ifdLen; var extras = new MemoryStream();
        var offStrip = 0L;
        bw.Write((ushort)tags.Count);
        var valOffsets = new List<long>();
        foreach (var t in tags) { if (t.Val.Length > 4) { valOffsets.Add(extra + extras.Length); extras.Write(t.Val); } else valOffsets.Add(-1); }
        offStrip = extra + extras.Length;
        for (int i = 0; i < tags.Count; i++)
        {
            var t = tags[i];
            bw.Write(t.Id); bw.Write(t.Tipo); bw.Write(t.N);
            if (t.Id == 273) { bw.Write((uint)offStrip); continue; }
            if (valOffsets[i] >= 0) bw.Write((uint)valOffsets[i]); else { var b = new byte[4]; t.Val.CopyTo(b, 0); bw.Write(b); }
        }
        bw.Write(0u); bw.Write(extras.ToArray()); bw.Write(dati);
        return f.ToArray();
    }
    var zt = new float[4 * 3]; for (int i = 0; i < zt.Length; i++) zt[i] = 200 + i;
    var t1 = Dem.Leggi(Tiff(1, 1, 4326, 0, 14.0, 41.0, 0.1, zt, 4, 3), "prova.tif");
    var t2 = Dem.Leggi(Tiff(8, 3, 4326, 0, 14.0, 41.0, 0.1, zt, 4, 3), "Copernicus_DSM_COG_10_N40_00_E014_00_DEM.tif");
    var t3 = Dem.Leggi(Tiff(8, 1, 0, 32633, 450000, 4490000, 10, zt, 4, 3), "dtm.tif");
    var (la3, lo3) = Crs.FromUtm(33, 450015, 4489985);
    Check("DEM: GeoTIFF (semplice, Deflate+predittore 3, UTM 33)", t1.Quota(40.95, 14.05) is double g1 && Math.Abs(g1 - 200) < 1e-4 && t2.Quota(40.85, 14.15) is double g2 && Math.Abs(g2 - 205) < 1e-4
        && t2.Riferimento == RiferimentoQuote.Egm2008 && t3.ZonaUtm == 33 && t3.Quota(la3, lo3) is double g3 && Math.Abs(g3 - 205) < 1e-3, $"{t1.Quota(40.95, 14.05)} {t2.Quota(40.85, 14.15)} {t3.Quota(la3, lo3)}");
    var prof = asc.Profilo(new[] { Crs.FromUtm(32, 400005, 4500020), Crs.FromUtm(32, 400045, 4500020) }, 10);
    Check("DEM: profilo", prof.Count == 5 && Math.Abs(prof[^1].Distanza - 40) < 0.5 && prof[0].Quota is double pq0 && Math.Abs(pq0 - 100.5) < 0.01 && prof[^1].Quota is double pq1 && Math.Abs(pq1 - 104.5) < 0.01,
        string.Join(" ", prof.Select(x => $"{x.Distanza:0.0}:{x.Quota:0.00}")));
    var gr = new double?[3, 3]; for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) gr[r, c] = c * 10;
    var cv = Dem.Curve(gr, 5);
    Check("DEM: curve di livello", cv.Count(x => x.Quota == 5) == 2 && cv.All(x => x.Quota is 5 or 10 or 15 or 20 || x.Quota == 0) && cv.Where(x => x.Quota == 5).All(x => Math.Abs(x.X1 - 0.5) < 1e-9 && Math.Abs(x.X2 - 0.5) < 1e-9), string.Join(";", cv.Select(x => $"{x.Quota}")));
}

Console.WriteLine("== Ricalco degli originali d'impianto");
{
    // rettangolo disegnato a tratto spesso 3 pixel, pixel di 0,5 m: lati di 40 × 25 m
    int wr = 120, hr = 90;
    var ink = new bool[wr * hr];
    void Riga(int x0, int y0, int x1, int y1)
    {
        for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++)
            for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
                for (int d = -1; d <= 1; d++)
                    if (x0 == x1) ink[y * wr + x + d] = true; else ink[(y + d) * wr + x] = true;
    }
    Riga(10, 10, 90, 10); Riga(90, 10, 90, 60); Riga(90, 60, 10, 60); Riga(10, 60, 10, 10);
    var pl = RicalcoOi.Vettorizza(ink, wr, hr, (c, r) => new PointD(1000 + c * 0.5, 2000 - r * 0.5), 0.3);
    double lung = pl.Sum(p => Enumerable.Range(0, p.Length - 1).Sum(i => Math.Sqrt(Math.Pow(p[i + 1].X - p[i].X, 2) + Math.Pow(p[i + 1].Y - p[i].Y, 2))));
    int vertici = pl.Sum(p => p.Length);
    Check("Ricalco: rettangolo vettorizzato", pl.Count >= 1 && Math.Abs(lung - 130) < 6 && vertici <= 16, $"{pl.Count} polilinee, {lung:0.0} m, {vertici} vertici");
    var lati = new List<(PointD, PointD)>
    {
        (new PointD(1005, 1995), new PointD(1045, 1995)), (new PointD(1045, 1995), new PointD(1045, 1970)),
        (new PointD(1045, 1970), new PointD(1005, 1970)),   // manca il lato ovest
    };
    var cf = RicalcoOi.Confronta(pl, lati, 2.0);
    double lDiv = cf.Diversi.Sum(p => Enumerable.Range(0, p.Length - 1).Sum(i => Math.Sqrt(Math.Pow(p[i + 1].X - p[i].X, 2) + Math.Pow(p[i + 1].Y - p[i].Y, 2))));
    Check("Ricalco: confronto con la mappa", cf.Quota(cf.LunghezzaEntro1) > 0.7 && cf.Quota(cf.LunghezzaEntro1) < 0.9 && Math.Abs(lDiv - 25) < 5,
          $"{cf.Quota(cf.LunghezzaEntro1):P0} entro 1 m, tratti diversi {lDiv:0.0} m");
    // dimensione di un foglio intero (8224 × 5592 pixel ridotti a ~0,4 m): 5000 × 3500 con 400 tratti casuali
    {
        int wg = 5000, hg = 3500; var big = new bool[wg * hg]; var rnd = new Random(7);
        for (int k = 0; k < 400; k++)
        {
            double xa = rnd.Next(50, wg - 50), ya = rnd.Next(50, hg - 50), ang = rnd.NextDouble() * Math.PI, len = rnd.Next(50, 600);
            for (int t = 0; t < len; t++)
            {
                int xx = (int)(xa + Math.Cos(ang) * t), yy = (int)(ya + Math.Sin(ang) * t);
                if (xx < 2 || yy < 2 || xx >= wg - 2 || yy >= hg - 2) break;
                big[yy * wg + xx] = big[yy * wg + xx + 1] = big[(yy + 1) * wg + xx] = true;
            }
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plBig = RicalcoOi.Vettorizza(big, wg, hg, (c, r) => new PointD(c * 0.4, -r * 0.4), 0.25);
        sw.Stop();
        Check("Ricalco: foglio intero in tempi accettabili", plBig.Count >= 300 && sw.Elapsed.TotalSeconds < 60, $"{plBig.Count} polilinee in {sw.Elapsed.TotalSeconds:0.0} s");
    }
    var dp = RicalcoOi.DouglasPeucker(new[] { new PointD(0, 0), new PointD(1, 0.01), new PointD(2, 0), new PointD(2, 2) }, 0.05);
    Check("Ricalco: semplificazione", dp.Count == 3);
}

Console.WriteLine("== Tipo mappale");
{
    var particella = new List<PointD[]> { new[] { new PointD(0, 0), new PointD(30, 0), new PointD(30, 20), new PointD(0, 20) } };
    var esistente = new List<PointD[]> { new[] { new PointD(2, 2), new PointD(10, 2), new PointD(10, 8), new PointD(2, 8) } };
    // nuovo corpo 4 × 4 m che sporge di 1 m oltre il confine est e si appoggia per 1 m sul fabbricato esistente
    var ampl = new[] { new PointD(9, 3), new PointD(31, 3), new PointD(31, 7), new PointD(9, 7), new PointD(9, 3) };
    var esA = TipoMappale.Analizza(ampl, particella, new[] { (IReadOnlyList<PointD[]>)esistente });
    Check("Tipo mappale: superfici", Math.Abs(esA.Area - 88) < 0.01 && Math.Abs(esA.AreaFuoriParticella - 4) < 0.2 && Math.Abs(esA.AreaSuFabbricati - 4) < 0.2 && esA.NaturaSuggerita == "MA" && !esA.Modesta,
          $"area {esA.Area:0.00}, fuori {esA.AreaFuoriParticella:0.00}, su fabbricati {esA.AreaSuFabbricati:0.00}, {esA.NaturaSuggerita}");
    var piccolo = new[] { new PointD(20, 12), new PointD(24, 12), new PointD(24, 16), new PointD(20, 16) };
    var esP = TipoMappale.Analizza(piccolo, particella, new[] { (IReadOnlyList<PointD[]>)esistente });
    Check("Tipo mappale: modesta entità e distanze dal confine", esP.Modesta && esP.NaturaSuggerita == "MC" && Math.Abs(esP.Vertici.Min(v => v.DistanzaConfine) - 4) < 1e-6,
          $"area {esP.Area:0.00}, distanza minima dal confine {esP.Vertici.Min(v => v.DistanzaConfine):0.00}");
    var ind = new RicalcoOi.IndiceSegmenti(new[] { (new PointD(20, 12), new PointD(24, 12)), (new PointD(24, 12), new PointD(24, 16)) }, 5);
    var esO = TipoMappale.Analizza(piccolo, particella, Array.Empty<IReadOnlyList<PointD[]>>(), ind);
    Check("Tipo mappale: confronto con l'originale", esO.QuotaSullOriginale is double q && Math.Abs(q - 0.625) < 0.02, $"{esO.QuotaSullOriginale:P0}");
    var tr = TipoMappale.Tratteggio(piccolo, 0.5, 45);
    double lTr = tr.Sum(t => Math.Sqrt(Math.Pow(t.B.X - t.A.X, 2) + Math.Pow(t.B.Y - t.A.Y, 2)));
    Check("Tipo mappale: tratteggio", tr.Count > 5 && Math.Abs(lTr - 16 / 0.5) < 1.5, $"{tr.Count} segmenti, {lTr:0.0} m");
    string r7 = TipoMappale.BozzaRiga7(piccolo, "120", "UTM 33N");
    Check("Tipo mappale: bozza riga 7", r7.Contains("7|4|P01|P02|P03|P04|NC|120|") && r7.StartsWith("BOZZA DI STUDIO") && Pregeo.Contorni(r7.Split('\n')).Count == 1);
}

Console.WriteLine("== Originali affiancati: ritaglio e carta trasparente");
{
    // 4 pixel: carta chiara, inchiostro scuro, grigio intermedio, carta fuori maschera
    var elPx = new byte[] { 240, 235, 220, 255,  40, 30, 20, 255,  190, 185, 175, 255,  240, 235, 220, 255 };
    // la mediana deve essere la carta: aggiungo altra carta
    var elTutto = elPx.Concat(Enumerable.Repeat(new byte[] { 240, 235, 220, 255 }, 6).SelectMany(arr => arr)).ToArray();
    var elMask = new byte[10]; for (int ii = 0; ii < 10; ii++) elMask[ii] = 255; elMask[3] = 0;
    ElaborazioneOi.ApplicaAlfa(elTutto, elMask, true);
    Check("Carta trasparente: carta 0, inchiostro opaco, grigio sfumato, fuori maschera 0",
          elTutto[3] == 0 && elTutto[7] == 255 && elTutto[11] > 0 && elTutto[11] < 255 && elTutto[15] == 0, $"{elTutto[3]} {elTutto[7]} {elTutto[11]} {elTutto[15]}");
    var elSolo = elPx.ToArray(); ElaborazioneOi.ApplicaAlfa(elSolo, new byte[] { 255, 255, 255, 0 }, false);
    Check("Solo ritaglio: opaco dentro, trasparente fuori", elSolo[3] == 255 && elSolo[7] == 255 && elSolo[11] == 255 && elSolo[15] == 0);
    var elInv = ElaborazioneOi.UtmInPixel(new PointD(1000, 2000), new PointD(1080, 2006), new PointD(1003, 1950), 800, 500);
    var elQ = elInv(new PointD(1000 + 0.1 * 400 + 0.006 * 300, 2000 + 0.0075 * 400 - 0.1 * 300));
    Check("Dall'UTM al pixel dell'originale", Math.Abs(elQ.X - 400) < 1e-6 && Math.Abs(elQ.Y - 300) < 1e-6, $"{elQ.X:0.000} {elQ.Y:0.000}");
}

Console.WriteLine("== Sviluppi fuori dal bordo del foglio");
{
    int sw0 = 400, sh0 = 300;
    var img0 = new byte[sw0 * sh0 * 4];
    for (int i = 0; i < sw0 * sh0; i++) { img0[4 * i] = 235; img0[4 * i + 1] = 225; img0[4 * i + 2] = 200; img0[4 * i + 3] = 255; }
    void Ink(int x, int y) { int i = y * sw0 + x; img0[4 * i] = 40; img0[4 * i + 1] = 30; img0[4 * i + 2] = 20; }
    var msk0 = new byte[sw0 * sh0];
    // foglio: metà sinistra; dentro, un reticolo di confini (non deve contare)
    for (int y = 0; y < sh0; y++) for (int x = 0; x < 200; x++) msk0[y * sw0 + x] = 255;
    for (int y = 20; y < 280; y += 12) for (int x = 20; x < 190; x++) Ink(x, y);
    // fuori dal foglio: riquadro di uno sviluppo 120 × 90 pixel con particelle disegnate
    for (int y = 150; y < 240; y += 10) for (int x = 250; x < 370; x++) Ink(x, y);
    for (int x = 250; x < 370; x += 15) for (int y = 150; y < 240; y++) Ink(x, y);
    // fuori dal foglio, una scritta piccola (non è un riquadro)
    for (int x = 260; x < 290; x++) Ink(x, 40);
    var zone = ElaborazioneOi.ZoneFuoriFoglio(img0, msk0, sw0, sh0);
    Check("Sviluppo riconosciuto fuori dal foglio, scritta piccola ignorata",
          zone.Count == 1 && zone[0].X0 <= 252 && zone[0].X1 >= 368 && zone[0].Y0 <= 152 && zone[0].Y1 >= 238,
          string.Join("; ", zone.Select(z => $"{z.X0},{z.Y0}-{z.X1},{z.Y1}")));
}

Console.WriteLine("== Corpi di fabbrica di una particella");
{
    int cw = 300, ch = 200; var cm = new bool[cw * ch];
    // corpo 1: rettangolo 40 × 20 pixel (4 × 2 m con pixel di 0,1 m)
    for (int yy = 20; yy < 40; yy++) for (int xx = 20; xx < 60; xx++) cm[yy * cw + xx] = true;
    // corpo 2: quadrato di lato 60 pixel ruotato di 30° (6 m di lato, 36 m², perimetro 24 m)
    double ca = Math.Cos(Math.PI / 6), sa = Math.Sin(Math.PI / 6);
    for (int yy = 0; yy < ch; yy++) for (int xx = 0; xx < cw; xx++)
    {
        double dx = xx + 0.5 - 200, dy = yy + 0.5 - 120;
        double u = dx * ca + dy * sa, v = -dx * sa + dy * ca;
        if (Math.Abs(u) < 30 && Math.Abs(v) < 30) cm[yy * cw + xx] = true;
    }
    var corpi = CorpiFabbricati.DaMaschera(cm, cw, ch, (cx, cy) => new PointD(500000 + cx * 0.1, 4000000 - cy * 0.1));
    Check("Corpi: due corpi riconosciuti", corpi.Count == 2, corpi.Count.ToString());
    if (corpi.Count == 2)
    {
        var grande = corpi[0]; var piccolo2 = corpi[1];
        Check("Corpi: superfici", Math.Abs(grande.Area - 36) < 0.6 && Math.Abs(piccolo2.Area - 8) < 0.01, $"{grande.Area:0.00} e {piccolo2.Area:0.00} m²");
        Check("Corpi: perimetri senza scalettatura", Math.Abs(grande.Perimetro - 24) < 0.6 && Math.Abs(piccolo2.Perimetro - 12) < 0.01, $"{grande.Perimetro:0.00} e {piccolo2.Perimetro:0.00} m");
    }
    var (ap, pp) = CorpiFabbricati.Misura(new List<PointD[]> { new[] { new PointD(0, 0), new PointD(10, 0), new PointD(10, 10), new PointD(0, 10) }, new[] { new PointD(2, 2), new PointD(4, 2), new PointD(4, 4), new PointD(2, 4) } });
    Check("Particella con foro: superficie e perimetro esterno", Math.Abs(ap - 96) < 1e-9 && Math.Abs(pp - 40) < 1e-9);
}

// ---------------------------------------------------------------- file dell'aggancio Cassini-Soldner
{
    var ap = new AggancioCassini { Nome = "Capri – fiduciali", CodiceComune = "B696", Fonte = "monografie" };
    ap.Punti.Add(new PuntoAggancio { Nome = "PF12/0040", CsX = 4829.593, CsY = 4295.851, Lat = 40.5469286, Lon = 14.2353716 });
    ap.Punti.Add(new PuntoAggancio { Nome = "PF14/0010", CsX = 5793.4, CsY = 4047, Lat = 40.5556145, Lon = 14.232446 });
    ap.Punti.Add(new PuntoAggancio { Nome = "senza posizione", CsX = 1, CsY = 2 });
    var rp = AggancioFile.Leggi(AggancioFile.Scrivi(ap));
    Check("Aggancio a punti: rilettura (comune, nome, 2 punti completi)", rp.CodiceComune == "B696" && rp.Nome == ap.Nome && rp.Fonte == "monografie" && rp.Punti.Count == 2
          && Math.Abs(rp.Punti[1].Lon!.Value - 14.232446) < 1e-12 && rp.Fissi == null);
    var hp = ap.Calcola(33)!; var hr = rp.Calcola(33)!;
    Check("Aggancio a punti: stessa trasformazione dopo la rilettura", Math.Abs(hp.A - hr.A) < 1e-12 && Math.Abs(hp.C - hr.C) < 1e-6);

    var af = new AggancioCassini { Nome = "CXF Anacapri foglio 1", CodiceComune = "A268", Fissi = new[] { 0.9996, 0.0123, -431000.5, -4480000.25, 33, 0.031, 1234, 433500, 4487000 } };
    var rf = AggancioFile.Leggi(AggancioFile.Scrivi(af));
    Check("Aggancio da CXF: parametri fissi riletti uguali", rf.Fissi != null && rf.Fissi.Length == 9 && rf.Fissi.Zip(af.Fissi).All(z => z.First == z.Second) && rf.Punti.Count == 0);

    bool Rifiuta(string j) { try { AggancioFile.Leggi(j); return false; } catch (FormatException) { return true; } }
    Check("Aggancio: file non validi rifiutati",
        Rifiuta("non json") && Rifiuta("[]") && Rifiuta("{\"comune\":\"B696\"}") && Rifiuta("{\"comune\":\"../x\",\"fissi\":[1,0,0,0,33,0,1]}")
        && Rifiuta("{\"comune\":\"B696\",\"fissi\":[1,0,0,0,99,0,1]}") && Rifiuta("{\"comune\":\"B696\",\"punti\":[{\"csX\":1,\"csY\":2,\"lat\":95,\"lon\":14}]}"));
    using var di = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../dati/originali/indice.json")));
    var agCapri = AggancioFile.DaJson(di.RootElement.GetProperty("comuni").GetProperty("B696").GetProperty("aggancio"), "B696");
    Check("Aggancio di Capri letto dall'indice del repository", agCapri != null && agCapri.Punti.Count >= 3 && agCapri.Calcola(33) is { NumeroPunti: >= 3 });
}

// ---------------------------------------------------------------- WFS: totale degli elementi (numberMatched)
{
    var pg = GmlParser.Parse("<?xml version=\"1.0\"?><wfs:FeatureCollection xmlns:wfs=\"http://www.opengis.net/wfs/2.0\" numberMatched=\"2345\" numberReturned=\"0\" next=\"https://x/y?STARTINDEX=500\"></wfs:FeatureCollection>");
    Check("WFS: numberMatched e next letti", pg.NumberMatched == 2345 && pg.NextUrl == "https://x/y?STARTINDEX=500");
    var pu = GmlParser.Parse("<?xml version=\"1.0\"?><wfs:FeatureCollection xmlns:wfs=\"http://www.opengis.net/wfs/2.0\" numberMatched=\"unknown\" numberReturned=\"0\"></wfs:FeatureCollection>");
    Check("WFS: numberMatched sconosciuto", pu.NumberMatched == null && pu.NextUrl == null);
}

// ---------------------------------------------------------------- aggancio unico del comune e origine Cassini-Soldner
{
    // origine nota: punti di tre "fogli" generati con l'origine e la trasformazione esatta
    var vera = OrigineCassini.Leggi(AggancioComune.TestoProj(40.5510, 14.2310));
    var fogliAc = new List<(string, IReadOnlyList<(double, double, double, double)>)>();
    var rnd = new Random(7);
    for (int f = 0; f < 3; f++)
    {
        var pts = new List<(double, double, double, double)>();
        for (int i = 0; i < 200; i++)
        {
            double la = 40.545 + f * 0.004 + rnd.NextDouble() * 0.004, lo = 14.22 + rnd.NextDouble() * 0.02;
            var (est, nord) = vera.DaEtrf(la, lo);
            pts.Add((la, lo, est + (f == 2 ? 0.20 : 0), nord)); // il terzo foglio spostato di 20 cm
        }
        fogliAc.Add(((f + 1).ToString(), pts));
    }
    var ec = AggancioComune.Calcola("B696", "Capri", fogliAc, 33)!;
    Check("Aggancio unico: calcolato su tutti i fogli", ec != null && ec.Fogli.Count == 3 && ec.Aggancio.Fissi!.Length == 9 && ec.Aggancio.Nome == "CXF Capri – tutti i fogli");
    Check("Aggancio unico: il foglio spostato si vede negli scarti", ec!.Fogli[2].Medio > 0.08 && ec.Fogli[0].Medio < ec.Fogli[2].Medio, $"{ec.Fogli[0].Medio:0.000} {ec.Fogli[2].Medio:0.000}");
    Check("Origine stimata vicina a quella vera (< 1 m)", ec.Origine != null && Math.Abs(ec.Origine.Lat0 - 40.5510) * 111000 < 1 && Math.Abs(ec.Origine.Lon0 - 14.2310) * 85000 < 1,
          ec.Origine == null ? "nessuna" : $"{ec.Origine.Lat0:0.0000000} {ec.Origine.Lon0:0.0000000}, scarto {ec.OrigineMedio:0.000} m");
    Check("Origine stimata: affidabile e riconoscibile", ec.OrigineAffidabile && AggancioComune.Stimata(ec.Origine!.Testo) && !AggancioComune.Stimata("+proj=cass +lat_0=40"));
}

// ---------------------------------------------------------------- proposta dei fiduciali per il rilievo
{
    // quattro fiduciali vicini tutti a Nord-Est e tre più lontani attorno: vanno scelti quelli che circondano la zona
    var pfs = new List<(string, double, double)>
    {
        ("A", 100, 100), ("B", 120, 90), ("C", 90, 130), ("D", 140, 140),
        ("N", 0, 400), ("SO", -350, -250), ("SE", 350, -250),
    };
    var pr = SceltaFiduciali.Proponi(pfs, 0, 0);
    var sc3 = pr.Where(p => p.Scelto).Select(p => p.Nome).OrderBy(x => x).ToList();
    Check("Fiduciali: proposti tre che circondano la zona", sc3.Count == 3 && SceltaFiduciali.VarcoMassimo(pr.Where(p => p.Scelto)) < 180, string.Join(",", sc3));
    Check("Fiduciali: ordinati per distanza con direzione", pr[0].Nome == "A" && Math.Abs(pr.First(p => p.Nome == "N").Azimut) < 1e-9 && Math.Abs(pr.First(p => p.Nome == "SE").Azimut - 125.54) < 0.1);
}

// ---------------------------------------------------------------- KML / KMZ per Google Earth
{
    var anello = new List<(double, double)> { (40.55, 14.22), (40.55, 14.221), (40.551, 14.221), (40.551, 14.22) };
    var cart = new List<CadastralMap.Core.Export.KmlExport.CartellaPoligoni>
    {
        new("Particelle", "ffd400", 1.5, "ffffff", 0, new List<CadastralMap.Core.Export.KmlExport.Poligono> { new("1010 & <x>", "B696_000200.1010", new List<IReadOnlyList<(double, double)>> { anello }) }),
    };
    var imm = new List<CadastralMap.Core.Export.KmlExport.Immagine> { new("Mappa", "files/catasto.png", new byte[] { 1, 2, 3 }, (40.55, 14.22), (40.55, 14.221), (40.551, 14.221), (40.551, 14.22)) };
    var kml = CadastralMap.Core.Export.KmlExport.Kml("Prova", "descr", cart, new List<CadastralMap.Core.Export.KmlExport.Segnaposto> { new("PF01/0020", 40.5505, 14.2205, null) }, imm);
    var xd = new System.Xml.XmlDocument(); xd.LoadXml(kml);
    Check("KML: XML valido, poligono chiuso e testo protetto", kml.Contains("1010 &amp; &lt;x&gt;") && kml.Contains("14.22,40.55,0 14.221,40.55,0 14.221,40.551,0 14.22,40.551,0 14.22,40.55,0") && kml.Contains("<gx:LatLonQuad>"));
    Check("KML: colore aabbggrr", CadastralMap.Core.Export.KmlExport.Colore("ff2020", 0.25) == "402020ff" && CadastralMap.Core.Export.KmlExport.Colore("00c0ff", 1) == "ffffc000");
    using var zz = new System.IO.Compression.ZipArchive(new MemoryStream(CadastralMap.Core.Export.KmlExport.Kmz(kml, imm)));
    Check("KMZ: doc.kml e immagini", zz.GetEntry("doc.kml") != null && zz.GetEntry("files/catasto.png")?.Length == 3);
}

// ---------------------------------------------------------------- PDF a più pagine
{
    var pw = new CadastralMap.Core.Export.PdfWriter(595, 842);
    string l1 = pw.Layer("Fondo");
    pw.Rect(10, 10, 50, 50); pw.Stroke();
    pw.NuovaPagina(842, 595);
    string l2 = pw.Layer("Fondo");
    pw.Rect(20, 20, 50, 50); pw.Stroke();
    using var msp = new MemoryStream(); pw.WriteTo(msp);
    var txt = System.Text.Encoding.Latin1.GetString(msp.ToArray());
    Check("PDF: due pagine con misure diverse e livello condiviso", txt.Contains("/Count 2") && txt.Contains("/MediaBox [0 0 595 842]") && txt.Contains("/MediaBox [0 0 842 595]") && l1 == l2
          && System.Text.RegularExpressions.Regex.Matches(txt, "/Type /OCG").Count == 1);
}

// ---------------------------------------------------------------- riconoscimento della posizione di uno sviluppo
{
    // "particelle" irregolari su 600 x 600 m; lo sviluppo è la zona 200..320 E, 300..400 N disegnata a 0,2 m/pixel (metà del foglio a 0,4)
    var rndS = new Random(11);
    var lati = new List<(PointD, PointD)>();
    for (int i = 0; i < 260; i++)
    {
        double e0 = rndS.NextDouble() * 600, n0 = rndS.NextDouble() * 600, l = 15 + rndS.NextDouble() * 50, a = rndS.NextDouble() * Math.PI;
        lati.Add((new PointD(e0, n0), new PointD(e0 + l * Math.Cos(a), n0 + l * Math.Sin(a))));
    }
    double mppS = 0.2; double E0 = 200, N0 = 400; int wS = 600, hS = 500;
    var inchiostro = new List<(double, double)>();
    foreach (var (pa, pb) in lati)
        for (int k = 0; k <= 60; k++)
        {
            double e = pa.X + (pb.X - pa.X) * k / 60, n = pa.Y + (pb.Y - pa.Y) * k / 60;
            double x = (e - E0) / mppS, y = (N0 - n) / mppS;
            if (x > 30 && y > 30 && x < wS - 30 && y < hS - 30) inchiostro.Add((x, y));
        }
    var trovati = RiconoscimentoSviluppo.Cerca(inchiostro, wS, hS, 0.4, 0, lati, new BBox(0, 0, 600, 600), CancellationToken.None,
        rapporti: new[] { 0.5, 0.25 });
    var best = trovati.FirstOrDefault();
    Check("Sviluppo: posizione e scala ritrovate dalle forme", best != null && Math.Abs(best.E - E0) < 1.5 && Math.Abs(best.N - N0) < 1.5 && Math.Abs(best.Rapporto - 0.5) < 0.02 && best.Coincidenza > 0.8,
          best == null ? "nessuna" : $"E {best.E:0.0} N {best.N:0.0} rapporto {best.Rapporto:0.000} coincidenza {best.Coincidenza:P0}");
}

// ---------------------------------------------------------------- osnap
{
    var segs = new List<SegmentoOsnap>
    {
        new(0, 0, 10, 0, FonteOsnap.Mappa), new(5, -5, 5, 5, FonteOsnap.Cxf), new(20, 0, 20, 10, FonteOsnap.Rilievo),
    };
    var fids = new List<(double, double)> { (30, 30) };
    var v = Osnap.Cerca(segs, fids, 9.7, 0.2, 1, ModoOsnap.Tutti, FonteOsnap.Tutte);
    var mi = Osnap.Cerca(segs, fids, 2.6, 0.3, 1, ModoOsnap.Tutti, FonteOsnap.Mappa);
    var ix = Osnap.Cerca(segs, fids, 5.3, 0.4, 1, ModoOsnap.Tutti, FonteOsnap.Tutte);
    var vi = Osnap.Cerca(segs, fids, 7.5, 0.4, 1, ModoOsnap.Tutti, FonteOsnap.Mappa);
    var fi = Osnap.Cerca(segs, fids, 30.4, 29.8, 1, ModoOsnap.Tutti, FonteOsnap.Tutte);
    var pe = Osnap.Cerca(segs, fids, 20.3, 4.2, 1, ModoOsnap.Perpendicolare, FonteOsnap.Tutte, (15, 4));
    var no = Osnap.Cerca(segs, fids, 20.3, 4.2, 1, ModoOsnap.Tutti, FonteOsnap.Mappa);
    Check("Osnap: vertice, intersezione, sulla linea, fiduciale, perpendicolare, fonti",
        v is { Modo: ModoOsnap.Vertice, E: 10, N: 0 } && ix is { Modo: ModoOsnap.Intersezione, E: 5, N: 0 } && vi is { Modo: ModoOsnap.Vicino } && Math.Abs(vi.E - 7.5) < 1e-9 && vi.N == 0
        && fi is { Modo: ModoOsnap.Fiduciale } && pe is { Modo: ModoOsnap.Perpendicolare, E: 20, N: 4 } && no == null && mi is { Modo: ModoOsnap.Vicino },
        $"{v?.Modo} {ix?.Modo} {vi?.Modo} {fi?.Modo} {pe?.Modo} {no?.Modo} {mi?.Modo}");
    var md = Osnap.Cerca(segs, fids, 2.6, 0.3, 3, ModoOsnap.Tutti, FonteOsnap.Mappa);
    Check("Osnap: punto medio preferito alla linea", md is { Modo: ModoOsnap.PuntoMedio, E: 5, N: 0 } || md is { Modo: ModoOsnap.Intersezione }, md?.Modo.ToString() ?? "");
}

// ---------------------------------------------------------------- carta bianca degli originali
{
    // 200 x 100: carta beige che ingiallisce verso destra, una campitura rossa e una linea nera
    int W = 200, H = 100; var px = new byte[W * H * 4];
    for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
    {
        int i = (y * W + x) * 4; double k = 1 - 0.15 * x / W;
        byte r = (byte)(232 * k + 10), g = (byte)(214 * k), b = (byte)(178 * k);
        if (x >= 60 && x < 90 && y >= 30 && y < 60) { r = (byte)(215 * k); g = (byte)(120 * k); b = (byte)(105 * k); } // rosso del fabbricato
        if (y == 80) { r = 35; g = 30; b = 28; } // linea d'inchiostro
        px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 255;
    }
    ElaborazioneOi.SbiancaCarta(px, W, H, 24);
    byte[] P(int x, int y) { int i = (y * W + x) * 4; return new[] { px[i], px[i + 1], px[i + 2] }; }
    var cs = P(10, 10); var cd = P(190, 10); var ro = P(75, 45); var ne = P(100, 80);
    Check("Carta bianca: la carta diventa bianca anche dove è più gialla", cs.All(v => v >= 250) && cd.All(v => v >= 250), $"{string.Join(",", cs)} / {string.Join(",", cd)}");
    Check("Carta bianca: il rosso resta rosso, il nero resta nero", ro[0] >= 220 && ro[1] < 170 && ro[2] < 170 && ro[0] - ro[1] > 60 && ne.All(v => v < 60), $"{string.Join(",", ro)} / {string.Join(",", ne)}");
    ElaborazioneOi.AlfaDaBianco(px, null, true);
    Check("Carta trasparente dopo lo sbiancamento: carta trasparente, rosso e nero opachi", px[(10 * W + 10) * 4 + 3] == 0 && px[(45 * W + 75) * 4 + 3] == 255 && px[(80 * W + 100) * 4 + 3] == 255);
}

// ---------------------------------------------------------------- superficie dal PDF della visura
{
    static byte[] Pdf(string contenuto, bool comprimi)
    {
        var dati = System.Text.Encoding.Latin1.GetBytes(contenuto);
        string filtro = "";
        if (comprimi)
        {
            using var o = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(o, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(dati);
            dati = o.ToArray(); filtro = " /Filter /FlateDecode";
        }
        var ms = new MemoryStream();
        var a = System.Text.Encoding.Latin1.GetBytes($"%PDF-1.4\n1 0 obj\n<< /Length {dati.Length}{filtro} >>\nstream\n");
        ms.Write(a); ms.Write(dati); ms.Write(System.Text.Encoding.Latin1.GetBytes("\nendstream\nendobj\n%%EOF"));
        return ms.ToArray();
    }
    var ter = VisuraPdf.Superficie(VisuraPdf.EstraiTesto(Pdf("BT /F1 9 Tf 50 700 Td (Foglio) Tj ( Particella) Tj ET BT 50 690 Td [(ha) -200 (are) -200 (ca)] TJ ET BT 50 680 Td (12 345) Tj 80 0 Td (SEMINATIVO 2) Tj 80 0 Td (10 25) Tj 80 0 Td (Euro 3,18) Tj ET", true)));
    var ter2 = VisuraPdf.Superficie("Foglio Particella ha are ca 7 210 ENTE URBANO 1 02 50");
    Check("Visura PDF: ettari, are e centiare senza classe", ter2 is { M2: 10250 }, ter2?.M2.ToString() ?? "null");
    var fab = VisuraPdf.Superficie(VisuraPdf.EstraiTesto(Pdf("BT (Superficie catastale) Tj T* (Totale: 85 m\\262) Tj ET BT (Totale: 85 m2) Tj ET", false)));
    Check("Visura PDF: superficie dei terreni (ha are ca, flusso compresso)", ter is { M2: 1025 }, ter?.M2.ToString() ?? "null");
    Check("Visura PDF: superficie catastale del fabbricato", fab is { M2: 85 }, fab?.M2.ToString() ?? "null");
}

Console.WriteLine($"\nEsito: {ok} OK, {fail} FALLITI");
return fail == 0 ? 0 : 1;
