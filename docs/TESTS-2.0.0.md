# Tests réalisés sur la version 2.0.0

PC de test : Windows 11 Pro 26H2, i5-13400F, RTX 4060 Ti, 16 Go de RAM.

**Automatiques : 151 tests réussis, 0 échec**, dont 13 sur le vrai Windows (profil d'alimentation et clé de registre d'essai, créés puis supprimés).

**Dans l'application compilée.** Pour ne pas modifier ce PC, les essais ont utilisé une copie avec un dossier de données à part. « Simulé » signale les écritures Windows et les autorisations remplacées par des doublures.

| Vérification | Résultat |
|---|---|
| 9 pages, onglets, fenêtre de 1080 × 660 | Réussi |
| Analyse et suivi en direct du matériel | Réussi, valeurs réelles |
| OPTIMISER MON PC, de la liste au nouveau score | Réussi, simulé |
| Game Booster : activation et arrêt depuis l'interface | Réussi, lancement avec Windows simulé |
| Game Booster : priorité Haute sur un faux `cs2.exe`, puis retour | Réussi |
| Nettoyage : analyse, tailles et liste des fichiers | Réussi, suppression non lancée |
| Autorisation refusée (TRIM) | Message affiché, simulé |
| Mise à jour intégrée : téléchargement, empreinte, remplacement, relance | Réussi, GitHub simulé |
| Fond personnalisé, image illisible, retour au fond d'origine | Réussi |
| Animations réduites et sons coupés | Réglages enregistrés |
| Reprise des sauvegardes de la version 1.1.0 | Réussi, sur une copie |
| Processeur utilisé au repos, page Accueil | 0,3 % d'un cœur |

**Non testé :**

- Windows 10, PC portable, processeurs AMD, cartes AMD et Intel, autre PC que celui-ci.
- Avec une vraie autorisation administrateur : nettoyage du dossier Temp de Windows, TRIM et tâches planifiées.
- Réglage NVIDIA « Performances maximales » par jeu : jamais écrit dans le pilote.
- Game Booster avec un vrai jeu ou un anti-triche.
- Mise à jour depuis une vraie Release GitHub contenant l'empreinte.
