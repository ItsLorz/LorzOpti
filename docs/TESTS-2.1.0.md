# Tests réalisés sur la version 2.1.0

PC de test : Windows 11 Pro 26H2, i5-13400F, RTX 4060 Ti, 16 Go de RAM.

Cette version ne change que l'interface. Le moteur (diagnostic, réglages, sauvegarde, nettoyage) est celui de la 2.0.0.

**Automatiques : 151 tests réussis, 0 échec**, dont 13 sur le vrai Windows (profil d'alimentation et clé de registre d'essai, créés puis supprimés). Ils vérifient le moteur, pas l'interface.

**Dans l'application compilée.** Les essais ont utilisé une copie avec un dossier de données à part. « Simulé » signale les écritures Windows et les autorisations remplacées par des doublures.

| Vérification | Résultat |
|---|---|
| 4 onglets et 8 pages du mode avancé | Réussi |
| 4 onglets et diagnostic, fenêtre de 1040 × 660 | Réussi |
| Optimiser mon PC : étapes, résultat, nouveau score | Réussi, simulé |
| Autorisation refusée : rien n'est modifié, nouvel essai, puis suite avec la sauvegarde seule | Réussi, simulé |
| Annuler ces changements, Tout remettre comme avant | Réussi, simulé |
| Nettoyage rapide | Réussi, sur 3 fichiers créés pour l'essai |
| Mode Jeu : activation et arrêt, jeux trouvés sur le PC | Réussi, lancement avec Windows simulé |
| Mes Apps : recherche, tri, demande de désinstallation | Réussi, désinstallation non lancée |
| Image de fond personnalisée, puis retour au fond OptiLorz | Réussi |
| Recherche de mise à jour | Réussi, GitHub simulé |
| Processeur utilisé au repos, page Accueil | 0,5 % d'un cœur après une quinzaine de secondes, 3 à 11 % juste après l'ouverture |

Les captures du README viennent de cette copie d'essai.

**Non testé :**

- Windows 10, PC portable, processeurs AMD, cartes AMD et Intel, autre PC que celui-ci.
- Avec une vraie autorisation administrateur : point de restauration, dossier Temp de Windows, TRIM et tâches planifiées.
- Réglage NVIDIA par jeu, Mode Jeu avec un vrai jeu ou un anti-triche.
- Fenêtres de choix de fichier : ajouter un jeu, choisir une image de fond, exporter le journal. L'affichage et le retrait d'un jeu ajouté ou d'un fond personnalisé sont vérifiés.
