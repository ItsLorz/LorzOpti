# Tests réalisés sur la version 1.1.0

PC de test : Windows 11 Pro 26H2, i5-13400F, RTX 4060 Ti, 16 Go de RAM.

**Automatiques : 73 tests réussis, 0 échec.** Ils couvrent la sauvegarde, la restauration, le retour en arrière après échec, la liste blanche, le score, le nettoyage (dossiers d'essai), un vrai profil d'alimentation, le diagnostic réel et un désinstalleur factice.

**Dans l'application compilée, lancée seule depuis un autre dossier :**

| Vérification | Résultat |
|---|---|
| 9 pages, onglets, petite fenêtre et plein écran | Réussi |
| Analyse du matériel en mode standard | Réussi |
| Réglage sécurisé appliqué puis restauré | Réussi, valeurs d'origine relues dans le registre |
| Profil OPTILORZ ULTRA PERFORMANCE créé, activé, puis supprimé | Réussi, ancien profil réactivé |
| Point de restauration Windows | Réussi après correction : la liste de Windows était relue trop tôt |
| Réglage avancé commun au PC, avec autorisation | Appliqué puis restauré |
| Programme au démarrage désactivé puis rétabli | Réussi |
| Démarrage avec Windows activé puis désactivé | Réussi |
| Export du journal, changement de thème | Réussi |
| Image de fond absente (version d'essai) | Avertissement et fond de secours affichés |

**Non testé :**

- Windows 10, PC portable, cartes AMD et Intel, autre PC que celui-ci.
- Refus de l'autorisation administrateur dans l'application (couvert seulement par un test automatique).
- Suppression réelle par la page Nettoyage et désinstallation d'un vrai logiciel : la fenêtre de confirmation a été vérifiée, pas l'action, pour ne rien supprimer sur ce PC.
- Vérification de mise à jour avec un vrai dépôt GitHub.

**Ajouts de la version 1.1.0 :** le bouton NOTRE DISCORD ouvre l'invitation dans le navigateur. « Activer au démarrage », dans Mode performance, a été essayé en lançant la commande inscrite dans Windows : profil activé en moins de 5 secondes, rétabli après un changement extérieur, programme terminé en 91 secondes. Un vrai redémarrage du PC n'a pas été effectué.

