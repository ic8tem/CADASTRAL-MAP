using System.Globalization;
using System.Text;

namespace CadastralMap.Core.Export;

/// <summary>
/// Scrittore DXF basato su modelli vuoti (uno per versione, da AutoCAD 2000 a 2018):
/// aggiunge livelli ed entità (LWPOLYLINE, LINE, TEXT) con handle nuovi e aggiorna $HANDSEED.
/// </summary>
public sealed class DxfWriter
{
    public static readonly (string Id, string Nome, string AcadVer)[] Versioni =
    {
        ("R2018", "AutoCAD 2018 (2018 e successivi)", "AC1032"),
        ("R2013", "AutoCAD 2013 (2013 – 2017)", "AC1027"),
        ("R2010", "AutoCAD 2010 (2010 – 2012)", "AC1024"),
        ("R2007", "AutoCAD 2007 (2007 – 2009)", "AC1021"),
        ("R2004", "AutoCAD 2004 (2004 – 2006)", "AC1018"),
        ("R2000", "AutoCAD 2000 (2000 – 2002)", "AC1015"),
    };

    private sealed record LayerDef(string Name, int Aci, int? TrueColor, int LineWeight, string Linetype);

    private readonly string _version;
    private readonly bool _trueColor;
    private readonly bool _utf8;
    private readonly List<LayerDef> _layers = new();
    private readonly StringBuilder _entities = new();
    private int _handle;
    private string _modelSpace = "1F";
    private double _ltScale = 1;

    public bool ColoriConvertiti { get; private set; }

    public DxfWriter(string version)
    {
        if (Versioni.All(v => v.Id != version)) version = "R2018";
        _version = version;
        _trueColor = version != "R2000";
        _utf8 = version is "R2007" or "R2010" or "R2013" or "R2018";
    }

    public void SetLinetypeScale(double s) => _ltScale = s;

    // ------------------------------------------------------------------ posizione geografica (GEODATA)

    private sealed record Geo(int Zona, double Dx, double Dy, double RefE, double RefN, double NordX, double NordY, double ScalaUnita);
    private Geo? _geo;

    /// <summary>La posizione geografica (oggetto GEODATA) esiste dal formato AutoCAD 2010.</summary>
    public bool Geolocalizzabile => _version is "R2010" or "R2013" or "R2018";

    /// <summary>Vero se il file salvato contiene la posizione geografica.</summary>
    public bool Geolocalizzato { get; private set; }

    /// <summary>
    /// Posizione geografica per il comando GEOLOCALIZZAZIONE di AutoCAD, come griglia locale agganciata a ETRS89 / UTM:
    /// il punto (dx, dy) del disegno corrisponde a (refE, refN) in UTM del fuso; (nordX, nordY) è la direzione del Nord
    /// della griglia UTM nel disegno; scalaUnita moltiplica le unità del disegno per avere metri UTM.
    /// Ignorata nei formati precedenti ad AutoCAD 2010.
    /// </summary>
    public void SetGeolocalizzazione(int zona, double dx, double dy, double refE, double refN, double nordX, double nordY, double scalaUnita)
    {
        double l = Math.Sqrt(nordX * nordX + nordY * nordY);
        if (zona < 32 || zona > 34 || l < 1e-12 || !(scalaUnita > 0)) return;
        _geo = new Geo(zona, dx, dy, refE, refN, nordX / l, nordY / l, scalaUnita);
    }

    /// <summary>
    /// Definizione del sistema ETRS89 / UTM nel formato XML dei sistemi di coordinate di AutoCAD (dizionario CS-MAP).
    /// Schema ripreso da ezdxf (MIT), che usa lo stesso formato per EPSG:3395.
    /// </summary>
    public static string XmlUtmEtrs89(int zona)
    {
        int meridiano = zona * 6 - 183;
        string id = $"ETRS89.UTM-{zona}N";
        return $@"<?xml version=""1.0"" encoding=""UTF-16"" standalone=""no"" ?>
<Dictionary version=""1.0"" xmlns=""http://www.osgeo.org/mapguide/coordinatesystem"">

<ProjectedCoordinateSystem id=""{id}"">
<Name>{id}</Name>
<Description>ETRS89 / UTM zone {zona}N</Description>
<Authority>EPSG</Authority>
<DomainOfValidity>
<Extent>
<GeographicElement>
<GeographicBoundingBox>
<WestBoundLongitude>{meridiano - 3}</WestBoundLongitude>
<EastBoundLongitude>{meridiano + 3}</EastBoundLongitude>
<SouthBoundLatitude>34</SouthBoundLatitude>
<NorthBoundLatitude>48</NorthBoundLatitude>
</GeographicBoundingBox>
</GeographicElement>
</Extent>
</DomainOfValidity>
<DatumId>ETRS89</DatumId>
<Axis uom=""Meter"">
<CoordinateSystemAxis>
<AxisOrder>1</AxisOrder>
<AxisName>Easting</AxisName>
<AxisAbbreviation>E</AxisAbbreviation>
<AxisDirection>East</AxisDirection>
</CoordinateSystemAxis>
<CoordinateSystemAxis>
<AxisOrder>2</AxisOrder>
<AxisName>Northing</AxisName>
<AxisAbbreviation>N</AxisAbbreviation>
<AxisDirection>North</AxisDirection>
</CoordinateSystemAxis>
</Axis>
<Conversion>
<Projection>
<OperationMethodId>Transverse Mercator</OperationMethodId>
<ParameterValue><OperationParameterId>Latitude of natural origin</OperationParameterId><Value uom=""degree"">0</Value></ParameterValue>
<ParameterValue><OperationParameterId>Longitude of natural origin</OperationParameterId><Value uom=""degree"">{meridiano}</Value></ParameterValue>
<ParameterValue><OperationParameterId>Scale factor at natural origin</OperationParameterId><Value uom=""unity"">0.9996</Value></ParameterValue>
<ParameterValue><OperationParameterId>False easting</OperationParameterId><Value uom=""Meter"">500000</Value></ParameterValue>
<ParameterValue><OperationParameterId>False northing</OperationParameterId><Value uom=""Meter"">0</Value></ParameterValue>
</Projection>
</Conversion>
</ProjectedCoordinateSystem>
<Alias id=""{25800 + zona}"" type=""CoordinateSystem"">
<ObjectId>{id}</ObjectId>
<Namespace>EPSG Code</Namespace>
</Alias>

<GeodeticDatum id=""ETRS89"">
<Name>ETRS89</Name>
<PrimeMeridianId>Greenwich</PrimeMeridianId>
<EllipsoidId>GRS1980</EllipsoidId>
</GeodeticDatum>
<Alias id=""6258"" type=""Datum"">
<ObjectId>ETRS89</ObjectId>
<Namespace>EPSG Code</Namespace>
</Alias>

<Ellipsoid id=""GRS1980"">
<Name>GRS1980</Name>
<SemiMajorAxis uom=""meter"">6378137</SemiMajorAxis>
<SecondDefiningParameter>
<InverseFlattening uom=""unity"">298.257222101</InverseFlattening>
</SecondDefiningParameter>
</Ellipsoid>
<Alias id=""7019"" type=""Ellipsoid"">
<ObjectId>GRS1980</ObjectId>
<Namespace>EPSG Code</Namespace>
</Alias>

</Dictionary>
".Replace("\r\n", "\n");
    }

    /// <summary>Testo lungo nei gruppi 303 (pezzi intermedi) e 301 (ultimo pezzo), al massimo 255 caratteri ciascuno; a capo = ^J.</summary>
    private static void AppendTestoLungo(StringBuilder sb, string testo)
    {
        string t = testo.Replace("\n", "^J");
        var pezzi = new List<string>();
        int i = 0;
        while (i < t.Length)
        {
            int n = Math.Min(255, t.Length - i);
            // non separare la coppia ^J
            if (n < t.Length - i && t[i + n - 1] == '^') n--;
            pezzi.Add(t.Substring(i, n));
            i += n;
        }
        if (pezzi.Count == 0) pezzi.Add("");
        for (int k = 0; k < pezzi.Count; k++)
            sb.Append(k < pezzi.Count - 1 ? "303\n" : "301\n").Append(pezzi[k]).Append('\n');
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(double v) => v.ToString("0.0#########", Inv);

    // ------------------------------------------------------------------ livelli

    private static readonly int[] LineWeights = { 0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211 };

    public void AddLayer(string name, string hexColor, double widthMm, bool dashed)
    {
        var (r, g, b) = PdfWriter.Rgb(hexColor);
        int ri = (int)Math.Round(r * 255), gi = (int)Math.Round(g * 255), bi = (int)Math.Round(b * 255);
        int aci = NearestAci(ri, gi, bi);
        // nero e bianco restano "colore 7": AutoCAD lo mostra bianco su sfondo scuro e nero in stampa
        bool bw = ri + gi + bi < 40 || ri + gi + bi > 740;
        int? tc = _trueColor && !bw ? (ri << 16) | (gi << 8) | bi : null;
        if (!_trueColor && !IsExactAci(ri, gi, bi)) ColoriConvertiti = true;
        int lw100 = (int)Math.Round(widthMm * 100);
        int lw = LineWeights.OrderBy(x => Math.Abs(x - lw100)).First();
        _layers.Add(new LayerDef(name, aci, tc, lw, dashed ? "TRATTEGGIATA" : "Continuous"));
    }

    // ------------------------------------------------------------------ entità

    private string NextHandle() => (_handle++).ToString("X");

    private void Common(string type, string layer)
    {
        _entities.Append("  0\n").Append(type).Append('\n');
        _entities.Append("  5\n").Append(NextHandle()).Append('\n');
        _entities.Append("330\n").Append(_modelSpace).Append('\n');
        _entities.Append("100\nAcDbEntity\n");
        _entities.Append("  8\n").Append(Escape(layer)).Append('\n');
    }

    // le entità vengono scritte con un handle provvisorio e rinumerate in Save()
    private readonly List<Action> _pending = new();

    public void AddPolyline(string layer, IReadOnlyList<(double X, double Y)> pts, bool closed)
    {
        if (pts.Count < 2) return;
        var copy = pts.ToArray();
        _pending.Add(() =>
        {
            Common("LWPOLYLINE", layer);
            _entities.Append("100\nAcDbPolyline\n");
            _entities.Append(" 90\n").Append(copy.Length).Append('\n');
            _entities.Append(" 70\n").Append(closed ? 1 : 0).Append('\n');
            _entities.Append(" 43\n0.0\n");
            foreach (var (x, y) in copy)
                _entities.Append(" 10\n").Append(N(x)).Append("\n 20\n").Append(N(y)).Append('\n');
        });
    }

    public void AddLine(string layer, double x1, double y1, double x2, double y2)
    {
        _pending.Add(() =>
        {
            Common("LINE", layer);
            _entities.Append("100\nAcDbLine\n");
            _entities.Append(" 10\n").Append(N(x1)).Append("\n 20\n").Append(N(y1)).Append("\n 30\n0.0\n");
            _entities.Append(" 11\n").Append(N(x2)).Append("\n 21\n").Append(N(y2)).Append("\n 31\n0.0\n");
        });
    }

    /// <summary>Testo. hAlign: 0 sinistra, 1 centro, 2 destra; vAlign: 0 base, 2 centro.</summary>
    public void AddText(string layer, double x, double y, double height, string text, int hAlign = 0, int vAlign = 0, double rotationDeg = 0)
    {
        _pending.Add(() =>
        {
            Common("TEXT", layer);
            _entities.Append("100\nAcDbText\n");
            _entities.Append(" 10\n").Append(N(x)).Append("\n 20\n").Append(N(y)).Append("\n 30\n0.0\n");
            _entities.Append(" 40\n").Append(N(height)).Append('\n');
            _entities.Append("  1\n").Append(Escape(text)).Append('\n');
            if (Math.Abs(rotationDeg) > 1e-9) _entities.Append(" 50\n").Append(N(rotationDeg)).Append('\n');
            _entities.Append("  7\nStandard\n");
            if (hAlign != 0 || vAlign != 0)
            {
                _entities.Append(" 72\n").Append(hAlign).Append('\n');
                _entities.Append(" 11\n").Append(N(x)).Append("\n 21\n").Append(N(y)).Append("\n 31\n0.0\n");
            }
            _entities.Append("100\nAcDbText\n");
            if (vAlign != 0) _entities.Append(" 73\n").Append(vAlign).Append('\n');
        });
    }

    // ------------------------------------------------------------------ immagini collegate (IMAGE + IMAGEDEF)

    private sealed record ImageDef(string Layer, string File, int W, int H, double X, double Y, double Ux, double Uy, double Vx, double Vy, bool Trasparente)
    {
        public string Handle = "", Reactor = "", Entity = "";
    }
    private readonly List<ImageDef> _images = new();

    /// <summary>
    /// Immagine collegata (file accanto al DXF). (x, y) è l'angolo in basso a sinistra,
    /// u e v sono i vettori di un pixel verso destra e verso l'alto, in unità del disegno.
    /// </summary>
    public void AddImage(string layer, string fileName, int pixelW, int pixelH, double x, double y, double ux, double uy, double vx, double vy, bool trasparente)
    {
        var img = new ImageDef(layer, fileName, pixelW, pixelH, x, y, ux, uy, vx, vy, trasparente);
        _images.Add(img);
        _pending.Add(() =>
        {
            img.Entity = (_handle).ToString("X");
            Common("IMAGE", layer);
            _entities.Append("100\nAcDbRasterImage\n 90\n0\n");
            _entities.Append(" 10\n").Append(N(x)).Append("\n 20\n").Append(N(y)).Append("\n 30\n0.0\n");
            _entities.Append(" 11\n").Append(N(ux)).Append("\n 21\n").Append(N(uy)).Append("\n 31\n0.0\n");
            _entities.Append(" 12\n").Append(N(vx)).Append("\n 22\n").Append(N(vy)).Append("\n 32\n0.0\n");
            _entities.Append(" 13\n").Append(N(pixelW)).Append("\n 23\n").Append(N(pixelH)).Append('\n');
            _entities.Append("340\n").Append(img.Handle).Append('\n');
            _entities.Append(" 70\n").Append(trasparente ? 11 : 3).Append('\n');
            _entities.Append("280\n0\n281\n50\n282\n50\n283\n0\n");
            _entities.Append("360\n").Append(img.Reactor).Append('\n');
            _entities.Append(" 71\n1\n 91\n2\n");
            _entities.Append(" 14\n-0.5\n 24\n-0.5\n");
            _entities.Append(" 14\n").Append(N(pixelW - 0.5)).Append("\n 24\n").Append(N(pixelH - 0.5)).Append('\n');
        });
    }

    private static readonly (string Name, string Cpp, int Flags)[] ImageClasses =
    {
        ("IMAGE", "AcDbRasterImage", 2175), ("IMAGEDEF", "AcDbRasterImageDef", 0), ("IMAGEDEF_REACTOR", "AcDbRasterImageDefReactor", 1),
    };

    // ------------------------------------------------------------------ salvataggio

    public void Save(Stream output)
    {
        var lines = LoadTemplate(_version);
        // handle iniziale = $HANDSEED del modello
        int seedIdx = IndexOfPair(lines, 9, "$HANDSEED");
        _handle = Convert.ToInt32(lines[seedIdx + 3].Trim(), 16) + 0x10;
        _modelSpace = FindModelSpaceRecord(lines);

        // livelli
        var layerSb = new StringBuilder();
        string layerTableHandle = FindTableHandle(lines, "LAYER");
        var (plotStyle, material) = FindLayerRefs(lines);
        foreach (var l in _layers)
        {
            layerSb.Append("  0\nLAYER\n  5\n").Append(NextHandle()).Append("\n330\n").Append(layerTableHandle).Append('\n');
            layerSb.Append("100\nAcDbSymbolTableRecord\n100\nAcDbLayerTableRecord\n");
            layerSb.Append("  2\n").Append(Escape(l.Name)).Append("\n 70\n0\n 62\n").Append(l.Aci).Append('\n');
            if (l.TrueColor is int tc) layerSb.Append("420\n").Append(tc).Append('\n');
            layerSb.Append("  6\n").Append(l.Linetype).Append('\n');
            layerSb.Append("370\n").Append(l.LineWeight).Append('\n');
            if (plotStyle != null) layerSb.Append("390\n").Append(plotStyle).Append('\n');
            if (material != null) layerSb.Append("347\n").Append(material).Append('\n');
        }
        string imageDict = "", rasterVars = "";
        bool hasRasterVars = lines.Where((l, i) => i % 2 == 1 && l == "RASTERVARIABLES" && lines[i - 1].Trim() == "0").Any();
        if (_images.Count > 0)
        {
            imageDict = NextHandle();
            if (!hasRasterVars) rasterVars = NextHandle();
            foreach (var im in _images) { im.Handle = NextHandle(); im.Reactor = NextHandle(); }
        }
        foreach (var p in _pending) p();

        // classi e oggetti delle immagini
        var classSb = new StringBuilder();
        var objSb = new StringBuilder();
        var rootSb = new StringBuilder();
        if (_images.Count > 0)
        {
            bool cls91 = TemplateClassHas91(lines);
            foreach (var (name, cpp, flags) in ImageClasses)
            {
                if (lines.Where((l, i) => i % 2 == 1 && l == name && lines[i - 1].Trim() == "1").Any()) continue;
                classSb.Append("  0\nCLASS\n  1\n").Append(name).Append("\n  2\n").Append(cpp).Append("\n  3\nISM\n 90\n").Append(flags).Append('\n');
                if (cls91) classSb.Append(" 91\n").Append(name == "IMAGE" ? _images.Count : name == "IMAGEDEF" ? _images.Count : name == "IMAGEDEF_REACTOR" ? _images.Count : 0).Append('\n');
                classSb.Append("280\n0\n281\n").Append(name == "IMAGE" ? 1 : 0).Append('\n');
            }
            string root = RootDictionaryHandle(lines);
            rootSb.Append("  3\nACAD_IMAGE_DICT\n350\n").Append(imageDict).Append('\n');
            if (!hasRasterVars) rootSb.Append("  3\nACAD_IMAGE_VARS\n350\n").Append(rasterVars).Append('\n');

            objSb.Append("  0\nDICTIONARY\n  5\n").Append(imageDict).Append("\n102\n{ACAD_REACTORS\n330\n").Append(root).Append("\n102\n}\n330\n").Append(root)
                 .Append("\n100\nAcDbDictionary\n281\n1\n");
            var usati = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var im in _images)
            {
                string key = Path.GetFileNameWithoutExtension(im.File);
                string k = key; int n = 2;
                while (!usati.Add(k)) k = key + "_" + n++;
                objSb.Append("  3\n").Append(Escape(k)).Append("\n350\n").Append(im.Handle).Append('\n');
            }
            if (!hasRasterVars)
                objSb.Append("  0\nRASTERVARIABLES\n  5\n").Append(rasterVars).Append("\n102\n{ACAD_REACTORS\n330\n").Append(root).Append("\n102\n}\n330\n").Append(root)
                     .Append("\n100\nAcDbRasterVariables\n 90\n0\n 70\n0\n 71\n1\n 72\n0\n");
            foreach (var im in _images)
            {
                double pu = Math.Sqrt(im.Ux * im.Ux + im.Uy * im.Uy), pv = Math.Sqrt(im.Vx * im.Vx + im.Vy * im.Vy);
                objSb.Append("  0\nIMAGEDEF\n  5\n").Append(im.Handle).Append("\n102\n{ACAD_REACTORS\n330\n").Append(imageDict).Append("\n330\n").Append(im.Reactor)
                     .Append("\n102\n}\n330\n").Append(imageDict).Append("\n100\nAcDbRasterImageDef\n 90\n0\n  1\n").Append(Escape(im.File))
                     .Append("\n 10\n").Append(N(im.W)).Append("\n 20\n").Append(N(im.H))
                     .Append("\n 11\n").Append(N(pu)).Append("\n 21\n").Append(N(pv)).Append("\n280\n1\n281\n0\n");
                objSb.Append("  0\nIMAGEDEF_REACTOR\n  5\n").Append(im.Reactor).Append("\n330\n").Append(im.Entity)
                     .Append("\n100\nAcDbRasterImageDefReactor\n 90\n2\n330\n").Append(im.Entity).Append('\n');
            }
        }
        // posizione geografica: dizionario di estensione del Model_Space con la voce ACAD_GEOGRAPHICDATA → GEODATA
        string geoDict = "";
        Geolocalizzato = false;
        if (_geo is { } geo && Geolocalizzabile && !lines.Where((l, i) => i % 2 == 1 && l == "GEODATA" && lines[i - 1].Trim() == "0").Any())
        {
            geoDict = NextHandle();
            string geoData = NextHandle();
            if (!lines.Where((l, i) => i % 2 == 1 && l == "GEODATA" && lines[i - 1].Trim() == "1").Any())
            {
                classSb.Append("  0\nCLASS\n  1\nGEODATA\n  2\nAcDbGeoData\n  3\nObjectDBX Classes\n 90\n4095\n");
                if (TemplateClassHas91(lines)) classSb.Append(" 91\n1\n");
                classSb.Append("280\n0\n281\n0\n");
            }
            objSb.Append("  0\nDICTIONARY\n  5\n").Append(geoDict).Append("\n330\n").Append(_modelSpace)
                 .Append("\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACAD_GEOGRAPHICDATA\n360\n").Append(geoData).Append('\n');
            objSb.Append("  0\nGEODATA\n  5\n").Append(geoData).Append("\n102\n{ACAD_REACTORS\n330\n").Append(geoDict).Append("\n102\n}\n330\n").Append(geoDict)
                 .Append("\n100\nAcDbGeoData\n 90\n2\n330\n").Append(_modelSpace)
                 .Append("\n 70\n1\n") // griglia locale agganciata al sistema di riferimento
                 .Append(" 10\n").Append(N(geo.Dx)).Append("\n 20\n").Append(N(geo.Dy)).Append("\n 30\n0.0\n")
                 .Append(" 11\n").Append(N(geo.RefE)).Append("\n 21\n").Append(N(geo.RefN)).Append("\n 31\n0.0\n")
                 .Append(" 40\n").Append(N(geo.ScalaUnita)).Append("\n 91\n6\n 41\n").Append(N(geo.ScalaUnita)).Append("\n 92\n6\n")
                 .Append("210\n0.0\n220\n0.0\n230\n1.0\n")
                 .Append(" 12\n").Append(N(geo.NordX)).Append("\n 22\n").Append(N(geo.NordY)).Append('\n')
                 .Append(" 95\n1\n141\n1.0\n294\n0\n142\n0.0\n143\n0.0\n");
            AppendTestoLungo(objSb, XmlUtmEtrs89(geo.Zona));
            objSb.Append("302\n\n305\n\n306\n\n307\n\n 93\n0\n 96\n0\n");
            Geolocalizzato = true;
        }

        string rootHandle = _images.Count > 0 ? RootDictionaryHandle(lines) : "";
        bool rootDone = false;

        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i += 2)
        {
            string code = lines[i], value = lines[i + 1];
            string c = code.Trim();
            // $HANDSEED
            if (i == seedIdx + 2) { sb.Append(code).Append('\n').Append(_handle.ToString("X")).Append('\n'); continue; }
            // record del Model_Space: dopo l'handle e il proprietario, il rimando al dizionario di estensione
            if (geoDict.Length > 0 && c == "5" && value.Trim() == _modelSpace && i >= 2 && lines[i - 2].Trim() == "0" && lines[i - 1] == "BLOCK_RECORD"
                && i + 3 < lines.Count && lines[i + 2].Trim() == "330")
            {
                sb.Append(code).Append('\n').Append(value).Append('\n');
                sb.Append("102\n{ACAD_XDICTIONARY\n360\n").Append(geoDict).Append("\n102\n}\n");
                sb.Append(lines[i + 2]).Append('\n').Append(lines[i + 3]).Append('\n');
                i += 2; continue;
            }
            // $LTSCALE
            if (c == "9" && value == "$LTSCALE")
            {
                sb.Append(code).Append('\n').Append(value).Append('\n');
                sb.Append(lines[i + 2]).Append('\n').Append(N(_ltScale)).Append('\n');
                i += 2; continue;
            }
            // contatore dei livelli
            if (c == "0" && value == "TABLE" && lines[i + 3] == "LAYER")
            {
                // copia fino al gruppo 70 del contatore
                int j = i;
                while (!(lines[j].Trim() == "70" && j > i)) { sb.Append(lines[j]).Append('\n').Append(lines[j + 1]).Append('\n'); j += 2; }
                int count = int.Parse(lines[j + 1].Trim(), Inv) + _layers.Count;
                sb.Append(lines[j]).Append('\n').Append(count).Append('\n');
                i = j; continue;
            }
            // fine tabella LAYER: inserisce i livelli
            if (c == "0" && value == "ENDTAB" && InLayerTable(lines, i))
            {
                sb.Append(layerSb);
            }
            if (c == "0" && value == "ENDSEC" && classSb.Length > 0 && InSection(lines, i, "CLASSES")) sb.Append(classSb);
            if (c == "0" && value == "ENDSEC" && objSb.Length > 0 && InSection(lines, i, "OBJECTS")) sb.Append(objSb);
            // voci nel dizionario radice: subito prima dell'oggetto che lo segue
            if (!rootDone && rootSb.Length > 0 && c == "0" && i >= 2 && IsEndOfObject(lines, i, rootHandle))
            {
                sb.Append(rootSb); rootDone = true;
            }
            // fine sezione ENTITIES: inserisce le entità
            if (c == "0" && value == "ENDSEC" && InSection(lines, i, "ENTITIES"))
            {
                sb.Append(_entities);
            }
            sb.Append(code).Append('\n').Append(value).Append('\n');
        }
        var text = sb.ToString().Replace("\n", "\r\n");
        var enc = _utf8 ? new UTF8Encoding(false) : (Encoding)Encoding.ASCII;
        var bytes = enc.GetBytes(text);
        output.Write(bytes, 0, bytes.Length);
    }

    // ------------------------------------------------------------------ analisi del modello

    private static List<string> LoadTemplate(string version)
    {
        using var s = typeof(DxfWriter).Assembly.GetManifestResourceStream($"CadastralMap.Core.Resources.dxf.{version}.dxf")
                      ?? throw new InvalidOperationException($"Modello DXF {version} mancante");
        using var r = new StreamReader(s, Encoding.UTF8);
        var all = r.ReadToEnd().Replace("\r\n", "\n").Split('\n').ToList();
        while (all.Count > 0 && all[^1].Length == 0) all.RemoveAt(all.Count - 1);
        if (all.Count % 2 != 0) all.Add("");
        return all;
    }

    private static int IndexOfPair(List<string> lines, int code, string value)
    {
        for (int i = 0; i + 1 < lines.Count; i += 2)
            if (lines[i].Trim() == code.ToString(Inv) && lines[i + 1] == value) return i;
        throw new InvalidOperationException($"Gruppo {code} {value} non trovato nel modello DXF");
    }

    private static string FindTableHandle(List<string> lines, string table)
    {
        for (int i = 0; i + 5 < lines.Count; i += 2)
            if (lines[i + 1] == "TABLE" && lines[i + 3] == table && lines[i + 4].Trim() == "5") return lines[i + 5].Trim();
        return "0";
    }

    private static (string? PlotStyle, string? Material) FindLayerRefs(List<string> lines)
    {
        string? ps = null, mat = null;
        bool inLayer = false;
        for (int i = 0; i + 1 < lines.Count; i += 2)
        {
            string c = lines[i].Trim(), v = lines[i + 1];
            if (c == "0") inLayer = v == "LAYER";
            if (!inLayer) continue;
            if (c == "390" && ps == null) ps = v.Trim();
            if (c == "347" && mat == null) mat = v.Trim();
        }
        return (ps, mat);
    }

    private static string FindModelSpaceRecord(List<string> lines)
    {
        // record BLOCK_RECORD con nome *Model_Space
        for (int i = 0; i + 1 < lines.Count; i += 2)
        {
            if (lines[i].Trim() != "0" || lines[i + 1] != "BLOCK_RECORD") continue;
            string? handle = null;
            for (int j = i + 2; j + 1 < lines.Count && lines[j].Trim() != "0"; j += 2)
            {
                if (lines[j].Trim() == "5") handle = lines[j + 1].Trim();
                if (lines[j].Trim() == "2" && lines[j + 1] == "*Model_Space" && handle != null) return handle;
            }
        }
        return "1F";
    }

    private static bool TemplateClassHas91(List<string> lines)
    {
        for (int i = 0; i + 1 < lines.Count; i += 2)
        {
            if (lines[i].Trim() != "0" || lines[i + 1] != "CLASS") continue;
            for (int j = i + 2; j + 1 < lines.Count && lines[j].Trim() != "0"; j += 2)
                if (lines[j].Trim() == "91") return true;
            return false;
        }
        return false;
    }

    /// <summary>Handle del dizionario radice: il primo DICTIONARY della sezione OBJECTS.</summary>
    private static string RootDictionaryHandle(List<string> lines)
    {
        bool inObj = false;
        for (int i = 0; i + 3 < lines.Count; i += 2)
        {
            if (lines[i].Trim() == "2" && lines[i + 1] == "OBJECTS") inObj = true;
            if (inObj && lines[i].Trim() == "0" && lines[i + 1] == "DICTIONARY" && lines[i + 2].Trim() == "5") return lines[i + 3].Trim();
        }
        return "C";
    }

    /// <summary>Vero se il gruppo 0 in idx chiude l'oggetto con l'handle dato.</summary>
    private static bool IsEndOfObject(List<string> lines, int idx, string handle)
    {
        for (int i = idx - 2; i >= 0; i -= 2)
            if (lines[i].Trim() == "0")
                return lines[i + 1] == "DICTIONARY" && i + 3 < lines.Count && lines[i + 2].Trim() == "5" && lines[i + 3].Trim() == handle;
        return false;
    }

    private static bool InLayerTable(List<string> lines, int idx)
    {
        for (int i = idx - 2; i >= 0; i -= 2)
        {
            if (lines[i].Trim() == "0" && lines[i + 1] == "TABLE") return lines[i + 3] == "LAYER";
        }
        return false;
    }

    private static bool InSection(List<string> lines, int idx, string name)
    {
        for (int i = idx - 2; i >= 0; i -= 2)
            if (lines[i].Trim() == "0" && lines[i + 1] == "SECTION") return lines[i + 3] == name;
        return false;
    }

    // ------------------------------------------------------------------ testo e colori

    private string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            if (ch == '\n' || ch == '\r') { sb.Append(' '); continue; }
            if (!_utf8 && ch > 126) sb.Append("\\U+").Append(((int)ch).ToString("X4"));
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static readonly (int Aci, int R, int G, int B)[] BaseAci =
    {
        (1,255,0,0),(2,255,255,0),(3,0,255,0),(4,0,255,255),(5,0,0,255),(6,255,0,255),(7,255,255,255),(8,128,128,128),(9,192,192,192),
        (250,51,51,51),(251,80,80,80),(252,105,105,105),(253,130,130,130),(254,190,190,190),(255,255,255,255)
    };

    private static List<(int Aci, int R, int G, int B)>? _aciTable;

    /// <summary>Tavolozza ACI completa (1–255) ricostruita dallo schema HSV di AutoCAD.</summary>
    private static List<(int Aci, int R, int G, int B)> AciTable()
    {
        if (_aciTable != null) return _aciTable;
        var t = new List<(int, int, int, int)>(BaseAci);
        double[] vals = { 1.0, 0.8, 0.6, 0.5, 0.3 };
        for (int hue = 0; hue < 24; hue++)
            for (int vi = 0; vi < 5; vi++)
                for (int sat = 0; sat < 2; sat++)
                {
                    int aci = 10 + hue * 10 + vi * 2 + sat;
                    double h = hue * 15.0, v = vals[vi], s = sat == 0 ? 1.0 : 0.5;
                    var (r, g, b) = Hsv(h, s, v);
                    t.Add((aci, r, g, b));
                }
        _aciTable = t;
        return t;
    }

    private static (int, int, int) Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return ((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
    }

    public static int NearestAci(int r, int g, int b)
    {
        // nero e bianco usano il colore 7 (nero su sfondo bianco, bianco su sfondo nero)
        if (r + g + b < 40 || r + g + b > 740) return 7;
        return AciTable().Where(a => a.Aci != 7 && a.Aci != 255)
            .OrderBy(a => (a.R - r) * (a.R - r) * 2 + (a.G - g) * (a.G - g) * 4 + (a.B - b) * (a.B - b) * 3).First().Aci;
    }

    private static bool IsExactAci(int r, int g, int b) =>
        r + g + b < 40 || r + g + b > 740 || AciTable().Any(a => a.R == r && a.G == g && a.B == b);
}
