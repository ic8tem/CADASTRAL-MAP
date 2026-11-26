using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CadastralMap.App.Sister;

/// <summary>
/// Finestra con il portale SISTER vero (motore Edge WebView2). Il login lo fa l'utente (SPID o CIE);
/// il modulo compila i campi della ricerca per immobile, l'invio lo conferma sempre l'utente.
/// </summary>
internal sealed class SisterForm : Form
{
    private const string LoginUrl = "https://iampe.agenziaentrate.gov.it/sam/UI/Login?realm=/agenziaentrate";
    private const string VisureUrl = "https://sister3.agenziaentrate.gov.it/Visure/SceltaServizio.do?tipo=/T/TM/VCVC_";
    private const string LogoutUrl = "https://sister3.agenziaentrate.gov.it/Servizi/CloseSessionsSis";

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripLabel _target = new();
    private readonly ToolStripComboBox _tipo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly bool _keepSession;
    private CadFeature? _feature;
    private int _pendingSteps;

    public SisterForm(CadFeature? feature, bool keepSession)
    {
        _feature = feature;
        _keepSession = keepSession;
        Text = "Visura SISTER – CADASTRAL-MAP";
        Width = 1280; Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), ImageScalingSize = new Size(16, 16) };
        _tipo.Items.AddRange(new object[] { "Terreni", "Fabbricati" });
        _tipo.SelectedIndex = 0;
        bar.Items.Add(_target);
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(new ToolStripLabel("Catasto:"));
        bar.Items.Add(_tipo);
        bar.Items.Add(Btn("Accedi (SPID/CIE)", (_, _) => _web.CoreWebView2?.Navigate(LoginUrl)));
        bar.Items.Add(Btn("Vai alle visure", (_, _) => _web.CoreWebView2?.Navigate(VisureUrl)));
        bar.Items.Add(Btn("Compila campi", async (_, _) => await Compila(confirm: true)));
        bar.Items.Add(Btn("Copia dati", (_, _) => CopiaDati()));
        bar.Items.Add(Btn("Salva in PDF…", async (_, _) => await SalvaPdf()));
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(Btn("Esci da SISTER", (_, _) => _web.CoreWebView2?.Navigate(LogoutUrl)));
        _status.Items.Add(_statusText);

        Controls.Add(_web);
        Controls.Add(bar);
        Controls.Add(_status);
        UpdateTarget();
        Load += async (_, _) => await InitWebView();
        FormClosing += async (_, _) =>
        {
            if (!_keepSession)
            {
                try { _web.CoreWebView2?.CookieManager.DeleteAllCookies(); } catch { }
            }
            await Task.CompletedTask;
        };
    }

    private static ToolStripButton Btn(string text, EventHandler click)
    {
        var b = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, Margin = new Padding(4, 1, 4, 2) };
        b.Click += click;
        return b;
    }

    public void SetTarget(CadFeature? f)
    {
        _feature = f;
        UpdateTarget();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void UpdateTarget()
    {
        if (_feature?.Ref is { } r)
        {
            var c = AppServices.Comuni.ByCode(r.CodiceComune);
            _target.Text = $"Particella: {c?.Nome ?? r.CodiceComune} ({r.CodiceComune}){(r.Sezione != "" ? " sez. " + r.Sezione : "")} – Fg. {r.FoglioLabel} part. {_feature.Label}";
        }
        else _target.Text = "Nessuna particella selezionata (selezionala nella mappa)";
    }

    private async Task InitWebView()
    {
        if (WebView2Check.Version() == null)
        {
            var r = MessageBox.Show(this,
                "Il componente Microsoft Edge WebView2, necessario per la finestra SISTER, non è installato o non risponde.\n\nVuoi ripararlo adesso?",
                "WebView2 mancante", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r == DialogResult.Yes)
            {
                SetStatus("Riparazione di WebView2 in corso…");
                bool ok = await Task.Run(WebView2Check.Repair);
                if (!ok)
                {
                    WebView2Check.OpenAppsSettings();
                    MessageBox.Show(this, "Riparazione non riuscita. Nelle Impostazioni di Windows apri \"Microsoft Edge WebView2 Runtime\" → Modifica → Ripristina, poi riapri questa finestra.",
                        "WebView2", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Close();
                    return;
                }
            }
            else { Close(); return; }
        }
        try
        {
            string dataDir = Path.Combine(AppSettings.Folder, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.NavigationCompleted += async (_, e) =>
            {
                SetStatus(_web.Source?.Host ?? "");
                if (_pendingSteps > 0 && e.IsSuccess)
                {
                    _pendingSteps--;
                    await Task.Delay(400);
                    await Compila(confirm: false);
                }
            };
            _web.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                // le pagine SISTER restano nella stessa finestra
                e.Handled = true;
                _web.CoreWebView2.Navigate(e.Uri);
            };
            _web.CoreWebView2.Navigate(VisureUrl);
            SetStatus("Se richiesto, accedi con SPID o CIE. Poi premi \"Compila campi\".");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            MessageBox.Show(this, "Impossibile avviare WebView2: " + ex.Message, "SISTER", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetStatus(string text) => _statusText.Text = text;

    private async Task Compila(bool confirm)
    {
        if (_web.CoreWebView2 == null) return;
        if (_feature?.Ref is not { } r) { MessageBox.Show(this, "Seleziona prima una particella nella mappa.", "SISTER"); return; }
        if (confirm)
        {
            var ok = MessageBox.Show(this,
                "Compilo i campi della ricerca per immobile (provincia, comune, foglio, particella).\n\n" +
                "L'invio lo confermi tu con il pulsante del portale: le visure possono essere a pagamento, controlla sul portale eventuali costi prima di confermare.\n\nProcedo?",
                "Conferma", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (ok != DialogResult.OK) return;
            _pendingSteps = 3;
        }
        var c = AppServices.Comuni.ByCode(r.CodiceComune);
        var args = JsonSerializer.Serialize(new
        {
            prov = (c?.Provincia ?? "").ToUpperInvariant(),
            sigla = (c?.Sigla ?? "").ToUpperInvariant(),
            code = r.CodiceComune,
            tipo = _tipo.SelectedIndex == 1 ? "F" : "T",
            foglio = r.Foglio.ToString(),
            part = _feature.Label,
            sez = r.Sezione,
        });
        string result;
        try { result = await _web.CoreWebView2.ExecuteScriptAsync(FillScript.Replace("__ARGS__", args)); }
        catch (Exception ex) { SetStatus("Compilazione non riuscita: " + ex.Message); return; }
        result = result.Trim('"');
        if (result is "applica" or "immobile") { SetStatus("Passo alla pagina successiva…"); return; }
        _pendingSteps = 0;
        SetStatus(result switch
        {
            "nessun-campo" => "Nessun campo da compilare in questa pagina: premi \"Vai alle visure\" dopo l'accesso.",
            _ when result.Contains("comune-non-trovato") => "Comune non trovato nell'elenco del portale: sceglilo a mano, foglio e particella sono già inseriti.",
            _ when result.Contains("provincia-non-trovata") => "Provincia non riconosciuta: sceglila a mano e premi Applica, poi di nuovo \"Compila campi\".",
            _ => "Campi compilati (" + result + "). " + (r.Sezione != "" ? $"Scegli la sezione {r.Sezione}, " : "") + "controlla e premi Ricerca sul portale.",
        });
    }

    private void CopiaDati()
    {
        if (_feature?.Ref is not { } r) return;
        var c = AppServices.Comuni.ByCode(r.CodiceComune);
        string text = $"Comune: {c?.Nome} ({r.CodiceComune}){(r.Sezione != "" ? "\tSezione: " + r.Sezione : "")}\tFoglio: {r.FoglioLabel}\tParticella: {_feature.Label}";
        try { Clipboard.SetText(text); SetStatus("Dati copiati negli appunti."); } catch { }
    }

    private async Task SalvaPdf()
    {
        if (_web.CoreWebView2 == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "PDF|*.pdf",
            FileName = _feature != null ? $"Visura_{_feature.Ref?.CodiceComune}_Fg{_feature.Ref?.FoglioLabel}_p{_feature.Label}.pdf" : "Visura.pdf",
            InitialDirectory = AppServices.Settings.CartellaEsportazione ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        bool ok = await _web.CoreWebView2.PrintToPdfAsync(dlg.FileName);
        SetStatus(ok ? "Pagina salvata in PDF: " + dlg.FileName : "Salvataggio in PDF non riuscito.");
    }

    /// <summary>Compilazione dei moduli SISTER (provincia → Applica → Immobile → comune, foglio, particella).</summary>
    private const string FillScript = @"(function(p){
  function setSel(sel, pred){ var s=document.querySelector(sel); if(!s) return null; for (var i=0;i<s.options.length;i++){ var o=s.options[i]; if(pred(o)){ s.value=o.value; s.dispatchEvent(new Event('change',{bubbles:true})); return true; } } return false; }
  function setInp(sel, v){ var e=document.querySelector(sel); if(!e) return false; e.focus(); e.value=v; e.dispatchEvent(new Event('input',{bubbles:true})); e.dispatchEvent(new Event('change',{bubbles:true})); return true; }
  var r=[];
  if (document.querySelector(""select[name='listacom']"") && !document.querySelector(""select[name='denomComune']"")) {
    var ok=setSel(""select[name='listacom']"", function(o){ var t=o.text.toUpperCase(); return (p.prov && t.indexOf(p.prov)>=0) || (p.sigla && (' '+t+' ').indexOf(' '+p.sigla+' ')>=0); });
    if (ok) { var b=document.querySelector(""input[type='submit'][value='Applica']""); if (b) { b.click(); return 'applica'; } return 'provincia'; }
    return 'provincia-non-trovata';
  }
  if (!document.querySelector(""select[name='denomComune']"")) {
    var links=document.querySelectorAll('a');
    for (var i=0;i<links.length;i++){ if (links[i].textContent.trim()==='Immobile'){ links[i].click(); return 'immobile'; } }
  }
  if (setSel(""select[name='tipoCatasto']"", function(o){ return o.value===p.tipo; })) r.push('catasto');
  var c=setSel(""select[name='denomComune']"", function(o){ return o.value.toUpperCase().indexOf(p.code+'#')===0; });
  if (c===true) r.push('comune'); else if (c===false) r.push('comune-non-trovato');
  if (setInp(""input[name='foglio']"", p.foglio)) r.push('foglio');
  if (setInp(""input[name='particella1']"", p.part)) r.push('particella');
  return r.length ? r.join(',') : 'nessun-campo';
})(__ARGS__)";
}
