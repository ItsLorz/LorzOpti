# Journal des versions

Le texte de chaque version est repris dans la Release GitHub.

## [2.0.0] - 2026-12-24

### Ajouts
- **OPTIMISER MON PC** : optimisation en un clic, avec liste à cocher, sauvegarde et nouveau score.
- Détection du processeur (Intel hybride, Intel classique, Ryzen, Ryzen X3D) et profil d'alimentation adapté.
- **Game Booster** : priorité Haute et profil de performance pendant le jeu, puis retour à l'état initial.
- Nettoyage étendu : caches NVIDIA et AMD, Opera GX, Spotify, Steam, Epic Games, Battle.net, dossier Temp de Windows, copies de mises à jour. TRIM des SSD sur demande.
- Mes Apps : bouton « Ouvrir le dossier », tri par taille, nom ou date, applications du Microsoft Store.
- Tâches planifiées des logiciels tiers : désactivation réversible, tâches essentielles protégées.
- Nouveaux réglages : publicités de Windows, données de diagnostic au minimum officiel, retour aux valeurs Windows modifiées par d'autres optimiseurs.
- NVIDIA : alimentation maximale pour un jeu précis, en réglage avancé.
- Suivi du GPU : mémoire vidéo, fréquences et ventilateur.
- Sauvegarde dans `backup_state.json`, avec reprise de l'historique des versions 1.x.
- Mise à jour intégrée depuis GitHub, avec contrôle de l'empreinte SHA-256.
- Nouvelle interface : effets lumineux, transitions, sons désactivables, mode « Animations réduites ».

### Corrections
- Ryzen X3D à deux blocs de cœurs : la mise en sommeil des cœurs est laissée à Windows et au pilote AMD.
- « Démarrer avec Windows » suit OptiLorz.exe s'il est déplacé.
- Accents illisibles dans certains messages du Mode performance.

## [1.1.0] - 2026-12-18

### Ajouts
- Bouton **NOTRE DISCORD** sur toutes les pages.
- Option « Activer au démarrage » dans Mode performance.

## [1.0.0] - 2026-12-18

- Première version : diagnostic, optimisations réversibles, profil d'alimentation, applications, nettoyage et restauration.
