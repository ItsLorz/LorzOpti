# Tests de la version 2.2.0

PC de test : Windows 11 Pro, i5-13400F, RTX 4060 Ti, 16 Go de RAM. 25 et 26 décembre 2026.

| Vérification | Résultat |
|---|---|
| Tests automatiques | 195 sur 195, dont 16 avec le vrai Windows |
| Programme gourmand réel (un cœur occupé) | Freiné pendant le jeu simulé, relâché à sa fermeture |
| Application choisie | Fermée au lancement du jeu simulé, rouverte après |
| Surveillance pendant une partie simulée de 50 s | 31 ms de processeur, soit 0,06 % d'un cœur, avec 231 processus ouverts |
| Vraies parties de Counter-Strike 2 et de Valorant | Détectées à l'ouverture et à la fermeture, sans erreur dans le journal. Priorité Haute sur CS2. Sur Valorant, la priorité a parfois été refusée : OptiLorz n'a pas insisté |
| Point de restauration à l'activation du Mode Jeu | Créé, avec une vraie autorisation administrateur |
| Remplacement d'un Mode Jeu déjà en route | L'ancien s'arrête, le nouveau prend la suite |

Les autres essais de l'interface et les captures du README ont été faits sur une copie isolée : faux registre, faux profil d'alimentation et données séparées.

## Non testé en conditions réelles

- Pendant une vraie partie : le frein sur les programmes gourmands et la fermeture d'applications, vérifiés seulement avec un jeu simulé.
- « Optimiser mon PC » de cette version, essayé avec des écritures simulées.
- Les autres anti-triches que celui de Valorant et celui de Counter-Strike 2.
- Windows 10, un processeur ou une carte graphique AMD, un PC portable.
- L'effet sur les FPS : aucun gain n'est mesuré ni annoncé.
