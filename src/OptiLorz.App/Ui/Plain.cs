using OptiLorz.Services;

namespace OptiLorz.App.Ui;

/// <summary>Traduit chaque réglage en bénéfice simple. Le nom technique reste visible dans le mode avancé.</summary>
public static class Plain
{
    /// <summary>Ce qui a été amélioré, affiché une fois le réglage appliqué et vérifié.</summary>
    public static string Improvement(string id, string fallback) => id switch
    {
        OneClickService.PowerItem => L.T("Puissance du processeur libérée"),
        "game-mode" => L.T("Priorité donnée à vos jeux"),
        "background-recording" => L.T("Enregistrement vidéo permanent arrêté"),
        "windowed-optimizations" => L.T("Jeux en fenêtre plus réactifs"),
        "mouse-precision" => L.T("Mouvements de souris plus réguliers"),
        "suggested-apps" => L.T("Applications suggérées bloquées"),
        "personalized-ads" => L.T("Publicités de Windows réduites"),
        "windows-tips" => L.T("Conseils et rappels de Windows arrêtés"),
        "app-tracking" => L.T("Suivi de vos habitudes limité"),
        "typing-data" => L.T("Votre saisie n'est plus analysée"),
        "feedback-requests" => L.T("Demandes d'avis arrêtées"),
        "search-highlights" => L.T("Recherche Windows allégée"),
        "transparency" => L.T("Effets visuels allégés"),
        "animations" => L.T("Fenêtres plus vives"),
        "menu-delay" => L.T("Menus plus rapides"),
        _ => fallback
    };
}
