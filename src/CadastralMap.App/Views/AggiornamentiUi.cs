using Avalonia.Controls;
using Avalonia.Threading;
using CadastralMap.Core.Config;

namespace CadastralMap.App.Views;

/// <summary>Controllo degli aggiornamenti con le finestre di dialogo.</summary>
internal static class AggiornamentiUi
{
    private static AppSettings S => AppServices.Settings;
    private static bool _inCorso;

    /// <param name="manuale">true dal pulsante "Controlla ora": avvisa anche se non c'è niente di nuovo.</param>
    /// <param name="stato">riga di stato per l'avanzamento dello scaricamento.</param>
    /// <param name="chiudi">chiude il programma quando parte l'installazione.</param>
    public static async Task ControllaAsync(Window owner, bool manuale, Action<string>? stato = null, Action? chiudi = null)
    {
        if (_inCorso) return;
        if (!manuale && (!S.ControllaAggiornamenti || (DateTime.Now - S.UltimoControlloAggiornamenti).TotalMinutes < 29)) return;
        // le copie compilate a mano (senza numero della compilazione su GitHub) non controllano da sole
        if (!manuale && AppServices.NumeroCompilazione == null) return;
        _inCorso = true;
        try
        {
            var rel = await Aggiornamenti.UltimaAsync();
            if (rel == null)
            {
                if (manuale) await Dialogs.Info(owner, "Aggiornamenti", "Non riesco a contattare GitHub: controlla la connessione e riprova.");
                else
                {
                    // controllo automatico: nessun messaggio, si riprova tra un'ora
                    stato?.Invoke("GitHub non raggiungibile: riprovo a controllare gli aggiornamenti tra un'ora.");
                    DispatcherTimer.RunOnce(() => _ = ControllaAsync(owner, false, stato, chiudi), TimeSpan.FromHours(1));
                }
                return;
            }
            S.UltimoControlloAggiornamenti = DateTime.Now;
            S.Save();
            if (!Aggiornamenti.PiuNuova(rel))
            {
                if (manuale) await Dialogs.Info(owner, "Aggiornamenti", $"Hai già l'ultima versione ({Aggiornamenti.Attuale}).");
                return;
            }
            if (!manuale && S.VersioneSaltata == rel.Tag) return;

            // aggiornamento automatico: si scarica in sottofondo e si installa alla chiusura, senza domande
            if (!manuale && S.AggiornaDaSolo && Aggiornamenti.Installato && rel.UrlPacchetto != null)
            {
                if (Aggiornamenti.DaInstallareAllaChiusura != null) return;
                var progAuto = new Progress<int>(p => { if (p % 10 == 0) stato?.Invoke($"Scarico CADASTRAL-MAP {rel.Versione} in sottofondo… {p}%"); });
                string scaricato = await Aggiornamenti.ScaricaAsync(rel, progAuto, CancellationToken.None);
                Aggiornamenti.DaInstallareAllaChiusura = scaricato;
                stato?.Invoke($"CADASTRAL-MAP {rel.Versione} è pronto: si installa da solo quando chiudi il programma.");
                return;
            }

            string note = rel.Note.Trim();
            if (note.Length > 700) note = note[..700] + "…";
            string msg = $"È disponibile CADASTRAL-MAP {rel.Versione} (hai la {Aggiornamenti.Attuale}).";
            if (note.Length > 0) msg += "\n\nNovità:\n" + note;
            if (rel.UrlPacchetto == null) msg += "\n\nPer questo sistema il pacchetto si scarica dalla pagina delle versioni.";
            else if (OperatingSystem.IsWindows()) msg += "\n\nCon \"Aggiorna ora\" il programma scarica l'installatore, si chiude, si aggiorna e si riapre da solo.";
            // dal controllo automatico la finestra non prende la tastiera e Invio vale "Più tardi"; dal pulsante viene davanti
            var r = await Dialogs.AskOpzioni(owner, "Aggiornamento disponibile", msg, attiva: manuale, predefinito: "Più tardi",
                "Aggiorna ora", "Più tardi", "Salta questa versione");
            if (r == "Salta questa versione") { S.VersioneSaltata = rel.Tag; S.Save(); return; }
            if (r != "Aggiorna ora") return;
            if (rel.UrlPacchetto == null) { Piattaforma.ApriUrl(Aggiornamenti.PaginaRelease); return; }

            stato?.Invoke("Scarico l'aggiornamento…");
            var prog = new Progress<int>(p => stato?.Invoke($"Scarico l'aggiornamento… {p}%"));
            string file = await Aggiornamenti.ScaricaAsync(rel, prog, CancellationToken.None);
            stato?.Invoke("Aggiornamento scaricato.");
            if (Aggiornamenti.Installa(file)) { S.Save(); chiudi?.Invoke(); }
            else await Dialogs.Info(owner, "Aggiornamento scaricato", $"Il pacchetto è in {file}: installalo per completare l'aggiornamento.");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            stato?.Invoke("Aggiornamento non riuscito.");
            await Dialogs.Info(owner, "Aggiornamento non riuscito", ex.Message + "\n\nPuoi scaricarlo da " + Aggiornamenti.PaginaRelease);
        }
        finally { _inCorso = false; }
    }
}
