# Journal des versions

Le texte de chaque version est repris dans la Release GitHub.

## [2.6.0] - 2026-12-27

### Nouveau fond
- **Un fond calculé, sans image** : net sur tous les écrans, avec des lumières douces, une trame de points très discrète et un grain fin qui efface les anneaux des dégradés.
- **Quatre ambiances** : Violet, Bleu électrique, Cyan et Monochrome ont chacun leurs couleurs. Le passage de l'un à l'autre est progressif.
- **Mouvement très lent**, relié à l'option Animations. Il s'arrête dès qu'OptiLorz n'est plus au premier plan, donc jamais pendant un jeu.
- **Cartes et barre latérale** teintées par le thème, avec un liseré lumineux en haut. Les petits textes sont plus clairs.
- Votre image de fond personnelle, si vous en avez choisi une, reste en place.

### Démarrage avec Windows
- **Plus de fenêtre au démarrage** : « Lancer OptiLorz au démarrage » lance maintenant OptiLorz en arrière-plan, avec son icône près de l'horloge. Si l'option était déjà activée, elle change toute seule à la première ouverture de cette version, et OptiLorz vous le dit.
- **Le Mode Jeu reste activé après un redémarrage** : c'était déjà le cas, l'application l'indique désormais.
- Mode Jeu éteint, l'icône sert seulement à ouvrir OptiLorz : aucun jeu n'est boosté.
- Une option désactivée depuis le Gestionnaire des tâches s'affiche bien comme désactivée.

## [2.5.0] - 2026-12-26

### Réglages du pilote graphique
- **NVIDIA, jeu par jeu** : la fiche d'un jeu propose de régler le pilote en un bouton. Synchronisation verticale, limite de FPS et mode faible latence, choisis selon votre écran et le jeu. Vos autres jeux ne changent pas.
- **AMD Radeon, en essai** : Radeon Anti-Lag, limite de FPS et synchronisation verticale, pour tous vos jeux. Ces réglages n'ont pas encore été vérifiés sur une vraie carte Radeon.
- **Avant et après affichés**, avec votre accord, un point de restauration et un bouton **Remettre comme avant**.
- Aucune fréquence ni tension n'est modifiée. Si Radeon Chill ou Enhanced Sync est actif, OptiLorz ne touche pas aux réglages qui le couperaient.

### Corrections
- Un message d'erreur ne se cache plus derrière une fiche ouverte.
- La fiche d'un jeu s'ouvre même pendant la recherche des jeux.

## [2.4.0] - 2026-12-26

**OptiLorz is now available in English.** Choose it in Safety & Settings.

### Français et anglais
- **Deux langues**, au choix dans Sécurité & Réglages. Une nouvelle installation suit la langue de Windows. Après une mise à jour, OptiLorz reste en français.

### Conseils par jeu
- **Les bons réglages, jeu par jeu** : cliquez sur un jeu du Mode Jeu pour voir quoi changer dans son menu, et pourquoi. Quinze jeux ont leur fiche, dont Valorant, Fortnite et Counter-Strike 2. Les autres reçoivent des conseils adaptés à votre PC.
- **Prêt pour l'anti-triche ?** Pour les jeux qui l'exigent, OptiLorz indique si le démarrage sécurisé et la puce TPM sont actifs.
- OptiLorz ne lit et ne modifie aucun fichier de jeu : vous faites les réglages vous-même.

### Mettre à jour vos applications
- **Depuis Mes Apps**, avec winget, l'outil officiel de Microsoft. Vous choisissez quoi mettre à jour. Les pilotes ne sont jamais proposés.
- La recherche ne part que si vous la demandez. Elle contacte Microsoft et les éditeurs : OptiLorz ne se connecte donc plus seulement à GitHub.

### Mode Jeu
- **Une icône près de l'horloge**, dans les icônes cachées, tant que le Mode Jeu attend une partie. Elle indique le jeu en cours, ouvre OptiLorz ou met le Mode Jeu en pause.
- **Bouton Reprendre** pour le relancer sans attendre le prochain démarrage.
- **Plus léger** : environ deux fois moins de mémoire en attente.

### Interface
- Ouverture de la fenêtre, pages, panneaux et boutons plus fluides. Barres de défilement plus discrètes.
- Raccourcis **Ctrl+1** à **Ctrl+4** pour changer d'onglet.
- Les mesures en direct ralentissent quand la fenêtre n'est pas au premier plan, et la mémoire est rendue quand elle est réduite.

## [2.3.0] - 2026-12-26

### Températures sur l'Accueil
- **En direct** : carte graphique et disque, avec une couleur selon la chaleur. Un clic ouvre le détail : courbe, minimum, maximum et conseil adapté.
- **Alerte claire** si un composant reste trop chaud, avec quoi faire.
- **Dernière partie** : avec le Mode Jeu, OptiLorz retient la température la plus haute de votre dernière partie, sur votre PC seulement.
- **Processeur** : Windows ne donne pas sa température aux applications. OptiLorz l'affiche si Core Temp ou MSI Afterburner est ouvert. Il n'installe pas de pilote pour l'obtenir.

### Chaque erreur s'explique
- **Pourquoi et comment corriger** : une fenêtre donne la cause en français simple, les étapes à suivre et le bouton vers la bonne page de Windows.
- **Point de restauration refusé** : OptiLorz cherche la vraie cause (protection désactivée, règle, service coupé, disque plein, Windows modifié). Vous pouvez réessayer, ou continuer avec sa propre sauvegarde. Il reste obligatoire pour les réglages avancés.
- **Rapport à copier** pour demander de l'aide, sans nom ni dossier personnel. Rien n'est envoyé.

### Raccourci
- **Icône sur le Bureau**, ajoutée une seule fois et retirable d'un clic ou dans les réglages. Si vous la supprimez, elle ne revient pas.

### Correction
- « Point de restauration indisponible : » ne s'affiche plus sans raison.

## [2.2.0] - 2026-12-26

### Mode Jeu plus complet
- **Un seul interrupteur fait tout** : il règle Windows pour le jeu (Mode Jeu de Windows, arrêt de l'enregistrement permanent, jeux fenêtrés, souris sans accélération sur PC fixe) et crée le profil de performance. Le désactiver remet les réglages qu'il a changés.
- **Programmes gourmands freinés** : pendant une partie, un programme qui dépasse 5 % du processeur laisse passer le jeu. Jamais Windows, un anti-triche, une application vocale ou un logiciel d'enregistrement. Rien n'est freiné si Process Lasso est ouvert.
- **Applications à fermer** : choisissez celles qui se ferment au lancement du jeu et se rouvrent après. Aucune par défaut, et jamais de fermeture forcée.

### « Optimiser mon PC » va plus loin
- **Démarrage allégé** : les lanceurs de jeux, navigateurs préchargés et assistants ne se lancent plus avec Windows. Les messageries, la sécurité, les pilotes et les logiciels de souris ou d'enregistrement ne sont pas concernés.
- **Confidentialité** : cinq réglages de plus (suivi des habitudes, analyse de la saisie, conseils, demandes d'avis, actualités de la recherche).
- **Sécurité vérifiée** : le résultat confirme que l'antivirus et le pare-feu sont actifs, sans jamais les modifier, et signale ce qui peut encore ralentir le PC.

### Corrections
- Le bouton Discord affiche le vrai logo.
- « Tout remettre comme avant » arrête aussi le Mode Jeu en cours.

## [2.1.0] - 2026-12-24

### Nouvelle interface
- **Quatre onglets au lieu de neuf** : Accueil, Mode Jeu, Mes Apps, Sécurité & Réglages.
- **Accueil** : l'état du PC en une phrase, un bouton « Optimiser mon PC » et un nettoyage rapide. L'analyse se lance toute seule, sans rien modifier.
- **Optimisation en un clic** : sauvegarde, étapes en direct, puis liste de ce qui a été amélioré. Un lien annule tout.
- **Mode Jeu** : un interrupteur et la liste des jeux trouvés sur le PC.
- **Mes Apps** : recherche centrée et deux icônes par application. Tri et filtres repliés.
- **Sécurité & Réglages** : « Tout remettre comme avant », mises à jour et réglages essentiels.
- **Mode avancé** : le diagnostic, les réglages un par un, l'historique et les fausses astuces refusées restent disponibles, derrière un lien discret.
- Fond plus sobre, textes sans jargon, détails techniques repliés dans les confirmations.

### Bon à savoir
- L'optimisation en un clic ne passe plus par la liste à cocher. Elle reste accessible avec « Voir les détails techniques ».
- Le nettoyage rapide ne vise que les fichiers temporaires et les rapports d'erreurs de votre compte. Les caches et la corbeille restent dans le mode avancé.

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
