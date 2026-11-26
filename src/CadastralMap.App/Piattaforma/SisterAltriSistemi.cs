#if !WINDOWS
using System.Diagnostics;
using CadastralMap.Core.Catasto;

namespace CadastralMap.App.Sister;

/// <summary>
/// Su macOS e Linux non c'è WebView2: SISTER si apre nel browser predefinito,
/// e i dati della particella vanno inseriti a mano (sono copiati negli appunti dalla finestra principale).
/// </summary>
public static class SisterHost
{
    public const string LoginUrl = "https://iampe.agenziaentrate.gov.it/sam/UI/Login?realm=/agenziaentrate";

    public static void Open(CadFeature? feature, bool keepSession) => Piattaforma.ApriUrl(LoginUrl);

    public static void Close() { }
}

public static class WebView2Check
{
    public static string? Version() => null;
    public static bool Repair() => false;
    public static void OpenAppsSettings() { }
}
#endif
