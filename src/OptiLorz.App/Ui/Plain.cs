using OptiLorz.Services;

namespace OptiLorz.App.Ui;

/// <summary>Traduit chaque réglage en bénéfice simple. Le nom technique reste visible dans le mode avancé.</summary>
public static class Plain
{
    /// <summary>Ce qui a été amélioré, affiché une fois le réglage appliqué et vérifié.</summary>
    public static string Improvement(string id, string fallback) => id switch
    {
        OneClickService.PowerItem => "Puissance du processeur libérée",
        "game-mode" => "Priorité donnée à vos jeux",
        "background-recording" => "Enregistrement vidéo permanent arrêté",
        "windowed-optimizations" => "Jeux en fenêtre plus réactifs",
        "mouse-precision" => "Mouvements de souris plus réguliers",
        "suggested-apps" => "Applications suggérées bloquées",
        "personalized-ads" => "Publicités de Windows réduites",
        "windows-tips" => "Conseils et rappels de Windows arrêtés",
        "app-tracking" => "Suivi de vos habitudes limité",
        "typing-data" => "Votre saisie n'est plus analysée",
        "feedback-requests" => "Demandes d'avis arrêtées",
        "search-highlights" => "Recherche Windows allégée",
        "transparency" => "Effets visuels allégés",
        "animations" => "Fenêtres plus vives",
        "menu-delay" => "Menus plus rapides",
        _ => fallback
    };
}
