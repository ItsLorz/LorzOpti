using System.ComponentModel;
using System.Net.Http;
using System.Security;
using System.Text.RegularExpressions;
using OptiLorz.Models;

namespace OptiLorz.Core;

/// <summary>Page de Windows ou du projet qui permet de corriger un problème. Rien ne s'ouvre sans un clic.</summary>
public enum ProblemAction { None, SystemProtection, Services, Storage, Network, Security, Releases }

/// <summary>Un problème raconté à un débutant : ce qui s'est passé, pourquoi, et comment en sortir.</summary>
public sealed record Problem(string Title, string Why, IReadOnlyList<string> Steps, ProblemAction Action = ProblemAction.None, string ActionText = "");

/// <summary>Ce que Windows laisse lire, sans rien modifier, lorsqu'un point de restauration échoue.</summary>
/// <param name="Code">Code d'erreur Windows, WMI ou du service de clichés. 0 si aucun.</param>
public sealed record RestoreFacts(bool PolicyOff, bool? ProtectionOn, bool ServiceOff, bool SafeMode, long? FreeBytes, uint Code);

/// <summary>Traduit une erreur technique en explication. Une raison n'est affirmée que si Windows la confirme.</summary>
public static partial class ProblemGuide
{
    private const long LowSpace = 1L << 30;

    public static ProblemKind FindRestoreCause(RestoreFacts f) => f switch
    {
        { SafeMode: true } => ProblemKind.RestoreSafeMode,
        { PolicyOff: true } => ProblemKind.RestorePolicy,
        { ProtectionOn: false } => ProblemKind.RestoreOff,
        { ServiceOff: true } => ProblemKind.RestoreService,
        // Service désactivé d'après l'appel, alors que les services sont en place : c'est la protection du disque qui est coupée.
        { Code: 1058 or 0x80070422 } => ProblemKind.RestoreOff,
        // Classe, espace de noms ou composant absent : Windows allégé ou modifié.
        { Code: 0x80041010 or 0x8004100E or 0x80041013 or 0x80040154 } => ProblemKind.RestoreMissing,
        { Code: 112 or 0x80070070 or 0x8004231F } or { FreeBytes: < LowSpace } => ProblemKind.RestoreSpace,
        { Code: 0x80042316 or 0x80042314 } => ProblemKind.RestoreBusy,
        _ => ProblemKind.RestoreUnknown
    };

    public static bool IsRestore(ProblemKind kind) => kind is >= ProblemKind.RestoreOff and <= ProblemKind.RestoreUnknown;

    /// <summary>Échec dont la raison n'est jamais vide, même si Windows n'a renvoyé qu'un code.</summary>
    public static OperationResult Fail(string what, Exception e)
    {
        while (e is AggregateException { InnerException: { } inner }) e = inner;
        var code = e is Win32Exception w ? (uint)w.NativeErrorCode : (uint)e.HResult;
        var kind = Classify(e);
        var reason = kind switch
        {
            ProblemKind.AccessDenied => "Windows a refusé l'accès.",
            ProblemKind.DiskFull => "le disque est plein.",
            ProblemKind.FileBusy => "un fichier est utilisé par un autre programme.",
            ProblemKind.NoNetwork => "GitHub est injoignable.",
            ProblemKind.TimedOut => "le délai est dépassé.",
            ProblemKind.AdminRefused => "l'autorisation administrateur a été refusée.",
            ProblemKind.Blocked => "Windows a bloqué ce fichier.",
            _ => string.IsNullOrWhiteSpace(e.Message) ? $"Windows n'a pas donné de raison (code {Code(code)})." : e.Message.ReplaceLineEndings(" ").Trim()
        };
        return OperationResult.Fail($"{what} : {reason}", kind, Code(code));
    }

    public static string Code(uint code) => code <= 0xFFFF ? code.ToString() : $"0x{code:X8}";

    private static ProblemKind Classify(Exception e) => e switch
    {
        Win32Exception { NativeErrorCode: 1223 } => ProblemKind.AdminRefused,
        Win32Exception { NativeErrorCode: 5 } or UnauthorizedAccessException or SecurityException => ProblemKind.AccessDenied,
        // 225, 226 : antivirus. 1260 : règle de l'organisation. 4551 : contrôle intelligent des applications.
        Win32Exception { NativeErrorCode: 225 or 226 or 1260 or 4551 } => ProblemKind.Blocked,
        HttpRequestException => ProblemKind.NoNetwork,
        TimeoutException or OperationCanceledException => ProblemKind.TimedOut,
        System.IO.IOException when (e.HResult & 0xFFFF) is 112 or 39 => ProblemKind.DiskFull,
        System.IO.IOException when (e.HResult & 0xFFFF) is 32 or 33 => ProblemKind.FileBusy,
        // Message écrit par OptiLorz lui-même : il donne déjà la raison, il n'y a rien à ajouter.
        System.IO.IOException { HResult: OwnError } when !string.IsNullOrWhiteSpace(e.Message) => ProblemKind.None,
        _ => ProblemKind.Unexpected
    };

    private const int OwnError = unchecked((int)0x80131620);

    /// <summary>Explication complète. null lorsque le message se suffit à lui-même.</summary>
    public static Problem? Explain(ProblemKind kind, string? code = null) => kind switch
    {
        ProblemKind.None => null,
        ProblemKind.RestoreOff => new(NoPoint, "La protection du système est désactivée sur ce PC. C'est très courant : Windows ne l'active pas toujours de lui-même. Votre PC n'a rien d'anormal.",
            ["Ouvrez la protection du système avec le bouton ci-dessous.", "Choisissez votre disque C:, puis « Configurer ».", "Cochez « Activer la protection du système », accordez-lui environ 5 % du disque, puis validez.", "Revenez ici et cliquez sur « Réessayer »."],
            ProblemAction.SystemProtection, "Ouvrir la protection du système"),
        ProblemKind.RestorePolicy => new(NoPoint, "Une règle de Windows interdit les points de restauration sur ce PC. Elle vient d'une entreprise, d'une école, ou d'un ancien logiciel d'optimisation.",
            ["Si ce PC appartient à une organisation, demandez à son responsable.", "Sinon, un logiciel d'optimisation l'a sûrement posée : utilisez sa fonction de restauration.", "En attendant, vous pouvez continuer avec la sauvegarde d'OptiLorz."]),
        ProblemKind.RestoreMissing => new(NoPoint, "Cette version de Windows ne contient plus la restauration du système. C'est typique d'un Windows « allégé » ou modifié pour le jeu.",
            ["Vous pouvez continuer avec la sauvegarde d'OptiLorz, qui ne dépend pas de Windows.", "Seule une réinstallation avec le Windows officiel de Microsoft rétablit cette fonction."]),
        ProblemKind.RestoreService => new(NoPoint, "Un service de Windows nécessaire aux points de restauration a été désactivé, souvent par un logiciel ou un script d'optimisation.",
            ["Ouvrez les services de Windows avec le bouton ci-dessous.", "Cherchez « Cliché instantané des volumes », puis « Fournisseur de cliché instantané de logiciel Microsoft ».", "Pour chacun, double-cliquez et choisissez le type de démarrage « Manuel ».", "Revenez ici et cliquez sur « Réessayer »."],
            ProblemAction.Services, "Ouvrir les services"),
        ProblemKind.RestoreSpace => new(NoPoint, "Il ne reste pas assez de place sur le disque de Windows.",
            ["Libérez quelques gigaoctets : le nettoyage de l'Accueil peut aider.", "Revenez ici et cliquez sur « Réessayer »."], ProblemAction.Storage, "Voir ce qui prend de la place"),
        ProblemKind.RestoreBusy => new(NoPoint, "Windows crée déjà une sauvegarde ou un point de restauration en ce moment.", ["Attendez deux minutes.", "Cliquez sur « Réessayer »."]),
        ProblemKind.RestoreSafeMode => new(NoPoint, "Windows est démarré en mode sans échec, qui ne permet pas de créer un point de restauration.", ["Redémarrez votre PC normalement.", "Relancez OptiLorz."]),
        ProblemKind.RestoreNotListed => new(NoPoint, "Windows a accepté la demande, mais le point n'est pas apparu dans sa liste au bout de deux minutes. OptiLorz ne fait pas semblant : sans point vérifié, il s'arrête.",
            ["Redémarrez votre PC : cela suffit souvent.", "Vérifiez que la protection du système est active pour le disque C:.", "Cliquez sur « Réessayer »."], ProblemAction.SystemProtection, "Ouvrir la protection du système"),
        ProblemKind.RestoreUnknown => new(NoPoint, $"Windows a refusé sans dire pourquoi{CodeText(code)}. OptiLorz a vérifié les causes habituelles : aucune ne correspond.",
            ["Vérifiez que la protection du système est active pour le disque C:.", "Redémarrez votre PC, puis cliquez sur « Réessayer ».", "Si cela continue, copiez le rapport et envoyez-le sur notre Discord."], ProblemAction.SystemProtection, "Ouvrir la protection du système"),
        ProblemKind.AdminRefused => new("Windows attend votre accord", "Windows a affiché « Voulez-vous autoriser cette application à apporter des modifications ? ». La réponse a été « Non », ou la fenêtre a été fermée. Rien n'a été modifié.",
            ["Recommencez, puis choisissez « Oui ».", "Si Windows demande un mot de passe, ce compte n'est pas administrateur : demandez à la personne qui gère le PC."]),
        ProblemKind.AdminSilent => new("La partie administrateur n'a pas répondu", "OptiLorz se lance une seconde fois, avec votre accord, pour les actions protégées. Cette seconde partie s'est arrêtée ou n'a pas répondu, souvent à cause d'un antivirus.",
            ["Redémarrez votre PC, puis réessayez.", "Regardez l'historique de votre antivirus : il indique s'il a bloqué OptiLorz.", "Si cela continue, copiez le rapport et envoyez-le sur notre Discord."], ProblemAction.Security, "Ouvrir la sécurité Windows"),
        ProblemKind.AccessDenied => new("Windows a refusé l'accès", "Ce réglage ou ce dossier est protégé. Cela vient en général d'un antivirus, de la protection contre les ransomwares, ou d'un PC géré par une organisation.",
            ["Si OptiLorz.exe est dans un dossier protégé, déplacez-le, par exemple dans Téléchargements.", "Regardez l'historique de votre antivirus.", "Ne désactivez pas votre protection : sans elle, le risque dépasse le gain."], ProblemAction.Security, "Ouvrir la sécurité Windows"),
        ProblemKind.DiskFull => new("Le disque est plein", "OptiLorz enregistre toujours vos réglages d'origine avant de changer quoi que ce soit. Sans place, il ne peut pas le faire, donc il s'arrête.",
            ["Libérez de la place : le nettoyage de l'Accueil peut aider.", "Réessayez ensuite."], ProblemAction.Storage, "Voir ce qui prend de la place"),
        ProblemKind.FileBusy => new("Un fichier est déjà utilisé", "Un autre programme se sert de ce fichier en ce moment, et Windows le garde verrouillé.",
            ["Fermez les autres fenêtres liées à cette action.", "Attendez quelques secondes, puis réessayez.", "En dernier recours, redémarrez votre PC."]),
        ProblemKind.NoNetwork => new("GitHub est injoignable", "OptiLorz n'a pas pu contacter GitHub, où ses versions sont publiées. Tout le reste fonctionne sans Internet.",
            ["Vérifiez votre connexion.", "Un VPN, un pare-feu ou une panne de GitHub peut aussi bloquer l'accès.", "Réessayez plus tard, ou ouvrez la page dans votre navigateur."], ProblemAction.Releases, "Ouvrir la page de téléchargement"),
        ProblemKind.TimedOut => new("C'est trop long", "L'action n'a pas répondu dans le délai prévu. Votre PC ou votre connexion est peut-être très occupé.",
            ["Fermez les programmes lourds, puis réessayez.", "Si cela continue, redémarrez votre PC."]),
        ProblemKind.Blocked => new("Windows a bloqué ce fichier", "Votre antivirus ou une règle de Windows a empêché le lancement. OptiLorz n'est pas signé, car un certificat est payant : cela suffit à éveiller les soupçons.",
            ["Vérifiez que vous avez téléchargé OptiLorz depuis sa page officielle.", "Regardez l'historique de votre antivirus pour connaître la raison exacte.", "Ne désactivez pas votre antivirus."], ProblemAction.Security, "Ouvrir la sécurité Windows"),
        ProblemKind.Changed => new("Un réglage a changé entre-temps", "Windows ou un autre programme a modifié ce réglage depuis la vérification. OptiLorz n'écrit jamais par-dessus une valeur qu'il ne vous a pas montrée.",
            ["Revenez à l'Accueil et relancez la vérification.", "Réessayez ensuite."]),
        ProblemKind.NotKept => new("Windows n'a pas gardé le réglage", "OptiLorz relit toujours ce qu'il vient d'écrire. Ici, la valeur est revenue en arrière : un autre logiciel d'optimisation, un antivirus ou une règle du PC la contrôle.",
            ["Fermez les autres logiciels d'optimisation.", "Réessayez. Vos valeurs d'origine restent dans Sécurité & Réglages."]),
        _ => new("Une erreur imprévue est survenue", $"OptiLorz ne connaît pas la cause exacte{CodeText(code)} et préfère vous le dire. Le détail est dans son journal.",
            ["Réessayez une fois.", "Redémarrez votre PC si l'erreur revient.", "Copiez le rapport et envoyez-le sur notre Discord : c'est ce qui permet de corriger l'application."])
    };

    private const string NoPoint = "Windows n'a pas pu créer de point de restauration";
    private static string CodeText(string? code) => string.IsNullOrEmpty(code) ? "" : $" (code {code})";

    /// <summary>Texte à coller sur le Discord : aucun nom d'utilisateur, aucun dossier personnel.</summary>
    public static string Report(string version, string windows, ProblemKind kind, string message, string? code, DateTime date, string? userName)
    {
        var text = UserFolder().Replace(message, "%USERPROFILE%");
        // Un nom très court se trouverait au milieu de mots ordinaires.
        if (userName is { Length: > 2 }) text = Regex.Replace(text, $@"\b{Regex.Escape(userName)}\b", "…", RegexOptions.IgnoreCase);
        return $"""
            **Rapport OptiLorz**
            Version : {version}
            Windows : {windows}
            Date : {date:dd/MM/yyyy HH:mm}
            Problème : {kind}{(string.IsNullOrEmpty(code) ? "" : $", code {code}")}
            Message : {text}
            """;
    }

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\/:*?""<>|]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();
}
