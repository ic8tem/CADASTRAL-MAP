using Avalonia.Platform.Storage;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Caricamento unico: più file e archivi insieme (zip, 7z, rar, tar, gz), smistati per tipo.
public sealed partial class MainWindow
{
    private async Task CaricaFileDialogo()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Carica file (anche archivi zip, 7z, rar)",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("File di CADASTRAL-MAP e archivi")
                {
                    Patterns = new[] { "*.zip", "*.7z", "*.rar", "*.tar", "*.gz", "*.tgz", "*.jpg", "*.jpeg", "*.jgw", "*.txt", "*.cxf", "*.taf", "*.dis",
                                       "*.dxf", "*.dwg", "*.tif", "*.tiff", "*.asc", "*.hgt", "*.dat", "*.csv", "*.pdf", "*.emp", "*.cmap" },
                },
                FilePickerFileTypes.All,
            },
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Select(p => p!).ToList();
        if (paths.Count > 0) await CaricaFile(paths);
    }

    /// <summary>
    /// Apre gli archivi, riconosce i file e li manda alle funzioni giuste: originali d'impianto, CXF, TAF, DIS, progetto,
    /// DEM, rilievo DXF/DWG, rilievo sui fiduciali (CSV o libretto Pregeo). Alla fine un riepilogo.
    /// </summary>
    public async Task CaricaFile(List<string> paths)
    {
        CaricamentoFile.Esito es;
        using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20)))
        {
            var prog = new Progress<string>(m => _searchStatus.Text = m);
            try { es = await Task.Run(() => CaricamentoFile.Prepara(paths, prog, cts.Token)); }
            catch (OperationCanceledException) { _searchStatus.Text = ""; await Dialogs.Info(this, "Carica file", "Tempo scaduto nell'apertura degli archivi."); return; }
        }
        _searchStatus.Text = "";
        List<string> L(CaricamentoFile.Tipo t) => es.File.TryGetValue(t, out var l) ? l : new List<string>();
        string N(string f) => f.StartsWith(es.CartellaLavoro, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(f) : Path.GetFileName(f);
        var fatti = new List<string>(); var avvisi = new List<string>(es.Avvisi);

        // elenco di quello che è stato trovato, prima di caricare
        var tipi = new (CaricamentoFile.Tipo T, string Nome)[]
        {
            (CaricamentoFile.Tipo.Progetto, "progetti"), (CaricamentoFile.Tipo.Originale, "originali d'impianto"), (CaricamentoFile.Tipo.Cxf, "fogli CXF"),
            (CaricamentoFile.Tipo.Taf, "file TAF"), (CaricamentoFile.Tipo.Dis, "file DIS"), (CaricamentoFile.Tipo.Dem, "DEM"),
            (CaricamentoFile.Tipo.Dxf, "rilievi DXF/DWG"), (CaricamentoFile.Tipo.Rilievo, "rilievi CSV o libretti Pregeo"), (CaricamentoFile.Tipo.Estratto, "estratti di mappa"),
        };
        var trovati = tipi.Where(t => L(t.T).Count > 0).Select(t => $"• {L(t.T).Count} {t.Nome}").ToList();
        var altri = L(CaricamentoFile.Tipo.Altro).Where(f => !f.EndsWith(".jgw", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).ToList();
        if (trovati.Count == 0)
        {
            await Dialogs.Info(this, "Carica file", "Nei file scelti non c'è niente che il programma sappia caricare." +
                (altri.Count > 0 ? "\n\nFile non riconosciuti: " + string.Join(", ", altri.Take(15).Select(N)) : "") +
                (avvisi.Count > 0 ? "\n\n" + string.Join("\n", avvisi.Take(10)) : ""));
            return;
        }
        if (!await Dialogs.Confirm(this, "Carica file",
                (es.Archivi.Count > 0 ? $"Aperti {es.Archivi.Count} archivi.\n\n" : "") + "Trovati:\n" + string.Join("\n", trovati) +
                (altri.Count > 0 ? $"\n\nNon riconosciuti e saltati: {altri.Count} file." : "") +
                "\n\nCarico tutto? Per DEM, rilievi e progetti, se sono più di uno, ti chiedo quale usare.", "Carica", "Annulla")) return;

        async Task<string?> Uno(List<string> l, string cosa)
        {
            if (l.Count == 0) return null;
            if (l.Count == 1) return l[0];
            var sc = await Dialogs.Scelte(this, "Carica file", $"Ci sono {l.Count} {cosa}: il programma ne usa uno alla volta. Quale carico?",
                Array.Empty<(string, bool, bool)>(), "File:", l.Select(N).ToList());
            return sc is { Voce: >= 0 } v ? l[v.Voce] : null;
        }

        // 1) progetto: prima di tutto, perché reimposta la vista
        if (await Uno(L(CaricamentoFile.Tipo.Progetto), "progetti") is { } pr) { await ApriProgetto(pr); fatti.Add("Progetto aperto: " + N(pr)); }

        // 2) originali d'impianto e CXF
        if (L(CaricamentoFile.Tipo.Originale).Count > 0)
        {
            await ImportaOriginali(L(CaricamentoFile.Tipo.Originale), cxfInArrivo: L(CaricamentoFile.Tipo.Cxf).Count > 0);
            fatti.Add($"Originali d'impianto: {L(CaricamentoFile.Tipo.Originale).Count} importati nell'archivio");
        }
        if (L(CaricamentoFile.Tipo.Cxf).Count > 0)
        {
            await CxfImport.ImportaAsync(this, this, L(CaricamentoFile.Tipo.Cxf));
            await DopoCxf();
            fatti.Add($"Fogli CXF: {L(CaricamentoFile.Tipo.Cxf).Count} proposti all'importazione");
        }

        // 3) TAF e DIS
        foreach (var t in L(CaricamentoFile.Tipo.Taf))
        {
            var (nt, err) = await Task.Run(() => TafService.CaricaFile(t));
            if (nt == null) avvisi.Add($"{N(t)}: {err ?? "TAF non letta"}");
            else fatti.Add($"TAF {N(t)}: {nt.Comuni.Count} comuni");
        }
        if (L(CaricamentoFile.Tipo.Taf).Count > 0) AggiornaFiduciali();
        foreach (var d in L(CaricamentoFile.Tipo.Dis))
        {
            var err = await Task.Run(() => MonografieService.CaricaDis(d));
            if (err != null) avvisi.Add($"{N(d)}: {err}"); else fatti.Add($"Mutue distanze {N(d)} caricate");
        }

        // 4) DEM, rilievo DXF/DWG, rilievo sui fiduciali: uno alla volta
        if (await Uno(L(CaricamentoFile.Tipo.Dem), "DEM") is { } dem)
        {
            var d = await ScegliDem("Modello digitale del terreno", dem);
            if (d != null) { _map.Dem = d; _map.InvalidaDem(); fatti.Add("DEM: " + DescriviDem(d)); }
        }
        if (await Uno(L(CaricamentoFile.Tipo.Dxf), "rilievi DXF/DWG") is { } dxf) { await RilievoDxf(dxf); fatti.Add("Rilievo DXF/DWG: " + N(dxf)); }
        if (await Uno(L(CaricamentoFile.Tipo.Rilievo), "rilievi CSV o libretti Pregeo") is { } ril) { await RilievoSuFiduciali(ril); fatti.Add("Rilievo sui fiduciali: " + N(ril)); }
        if (L(CaricamentoFile.Tipo.Estratto).Count > 0)
            avvisi.Add("Estratti di mappa (" + string.Join(", ", L(CaricamentoFile.Tipo.Estratto).Select(N)) + "): si usano da \"Rilievo sui punti fiduciali\", che li chiede quando servono le coordinate dei fiduciali.");
        if (altri.Count > 0) avvisi.Add($"Non riconosciuti e saltati ({altri.Count}): " + string.Join(", ", altri.Take(15).Select(N)) + (altri.Count > 15 ? "…" : ""));

        await Dialogs.Info(this, "Carica file – riepilogo",
            (fatti.Count > 0 ? string.Join("\n", fatti.Select(f => "• " + f)) : "Nessun file caricato.") +
            (avvisi.Count > 0 ? "\n\nAvvisi:\n" + string.Join("\n", avvisi.Take(20).Select(a => "• " + a)) : ""));
    }
}
