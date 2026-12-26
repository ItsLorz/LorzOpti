# Tests de la version 2.6.0

Essais faits le 27 décembre 2026 sur une copie isolée, avec un faux registre. Les redémarrages sont simulés : l'essai arrête OptiLorz, puis lance les commandes inscrites au démarrage.

| Essai | Résultat |
|---|---|
| Tests automatiques | 296 réussis |
| Option activée avec la 2.5.0, première ouverture de la 2.6.0 | Passe en arrière-plan, message affiché |
| Redémarrage simulé, Mode Jeu activé | Mode Jeu actif, un seul processus, aucune fenêtre, environ 10 Mo |
| Deuxième redémarrage simulé | Même résultat |
| Redémarrage simulé, Mode Jeu éteint | Icône seule, aucune fenêtre |
| Mode Jeu allumé puis éteint, option éteinte | Une seule icône à la fois, puis plus rien |
| Mise à jour pendant que l'icône tourne | Installée, icône relancée |
| Fond : 4 thèmes sur Accueil, Mode Jeu et Réglages, fenêtre et plein écran | Corrects |
| Contraste du plus petit texte sur l'endroit le plus clair du fond | 4,9 pour 1 au minimum (calculé) |
| Changement de thème | Environ 0,6 s, immédiat si Animations est coupé |
| Mouvement | Actif au premier plan, nul derrière une autre fenêtre ou si Animations est coupé |
| Coût du mouvement, par rapport au fond fixe | 0,04 à 0,16 % du processeur, 4 à 5 % de la carte graphique |
| Image personnelle | Toujours affichée |

**Non vérifié :** un vrai redémarrage du PC avec cette version, un écran 4K, Windows 10.
