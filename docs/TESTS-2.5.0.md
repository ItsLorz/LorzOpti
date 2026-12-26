# Tests de la version 2.5.0

PC de test : Windows 11 Pro, i5-13400F, RTX 4060 Ti, écran 144 Hz sans G-Sync. 26 décembre 2026.

| Vérification | Résultat |
|---|---|
| Tests automatiques | 286 sur 286, dont 20 avec le vrai Windows |
| Pilote NVIDIA réel | Quatre réglages appliqués au profil de Battlefield 1, puis annulés. Tous les profils comparés avant et après : 8 005 profils, 30 328 réglages, aucune différence |
| Droits | L'écriture NVIDIA a marché sans droits administrateur |
| Pilote AMD simulé | Bibliothèque de remplacement compilée avec les fichiers officiels d'AMD (ADLX 2.0). Lecture, application, retour exact, refus du pilote, Radeon Chill, Enhanced Sync, deux cartes : conformes |
| Interface | Essayée sur une copie isolée, en français et en anglais |

## Non testé en conditions réelles

- **Une vraie carte AMD Radeon** : l'application l'indique tant que ce n'est pas fait.
- Un écran G-Sync ou FreeSync actif : ce cas a été simulé.
- L'effet des réglages en jeu, sur la latence ou les FPS.
- L'enchaînement complet avec un vrai point de restauration pour ces réglages.
