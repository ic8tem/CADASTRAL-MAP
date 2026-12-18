using System.IO.Compression;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace CadastralMap.App.Views;

/// <summary>Zip per segnalare un problema: registri degli errori e della rete, impostazioni senza dati personali, versione.</summary>
internal static class SegnalaProblema
{
    /// <summary>Campi delle impostazioni con dati personali o dello studio, tolti dalla copia.</summary>
    private static readonly string[] Personali = { "RedattoDa", "CartiglioIntestazione", "CartiglioCommittente", "CartiglioPratica", "CartiglioNote", "TokenZornade", "ZornadeToken", "ZornadeTokenProtetto" };

    public static async Task Prepara(Window owner)
    {
        var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Segnala un problema", SuggestedFileName = $"CADASTRAL-MAP segnalazione {DateTime.Now:yyyy-MM-dd HH-mm}.zip", DefaultExtension = "zip",
            FileTypeChoices = new[] { new FilePickerFileType("Archivio zip") { Patterns = new[] { "*.zip" } } },
        });
        var path = f?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            string dir = Core.Config.AppSettings.Folder;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var nome in new[] { "errori.log", "rete.log" })
                {
                    var p = Path.Combine(dir, nome);
                    if (File.Exists(p)) using (var src = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        { var e = zip.CreateEntry(nome); using var d = e.Open(); src.CopyTo(d); }
                }
                var imp = Path.Combine(dir, "impostazioni.json");
                if (File.Exists(imp))
                {
                    string testo;
                    try
                    {
                        var o = JsonNode.Parse(File.ReadAllText(imp)) as JsonObject;
                        if (o != null) foreach (var k in Personali) if (o.ContainsKey(k)) o[k] = "(tolto)";
                        testo = o?.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) ?? "";
                    }
                    catch { testo = "(impostazioni non leggibili)"; }
                    var e = zip.CreateEntry("impostazioni.json");
                    using var w = new StreamWriter(e.Open());
                    w.Write(testo);
                }
                var info = zip.CreateEntry("versione.txt");
                using (var w = new StreamWriter(info.Open()))
                    w.Write($"CADASTRAL-MAP {AppServices.Version}\n{System.Runtime.InteropServices.RuntimeInformation.OSDescription}\n{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            }
            await Dialogs.Info(owner, "Segnala un problema",
                $"Ho preparato {Path.GetFileName(path)} con i registri degli errori e della rete e le impostazioni (senza intestazione, committente, pratica e token).\n\n" +
                "Allegalo alla segnalazione insieme a una descrizione di cosa stavi facendo e, se puoi, una schermata.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(owner, "Segnala un problema", "Zip non preparato: " + ex.Message);
        }
    }
}
