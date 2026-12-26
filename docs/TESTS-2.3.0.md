# Tests de la version 2.3.0

PC de test : Windows 11 Pro, i5-13400F, RTX 4060 Ti, 16 Go de RAM. 26 décembre 2026.

| Vérification | Résultat |
|---|---|
| Tests automatiques | 235 sur 235, dont 19 avec le vrai Windows |
| Température de la carte graphique et du SSD | Lues sur le vrai matériel : 37 à 40 °C et 29 °C |
| Capteur de la carte mère de ce PC | Figé à 28 °C, donc ignoré comme prévu |
| Température du processeur | Lue depuis un autre programme qui imite Core Temp. L'alerte s'affiche à 97 °C |
| Relevé pendant une partie | Enregistré avec un jeu simulé de 13 s |
| Point de restauration refusé | Refus simulé : cause, étapes, Réessayer, Continuer et rapport essayés |
| Consommation de l'Accueil ouvert | 2,5 % d'un cœur, contre 2,4 % en 2.2.0 |
| Raccourci | Créé, retiré et jamais posé sur un fichier existant |

L'interface et les captures du README ont été essayées sur une copie isolée : faux registre, faux Bureau et données séparées.

## Non testé en conditions réelles

- Les vrais Core Temp et MSI Afterburner : leurs données ont été imitées d'après leur format publié.
- Un vrai refus de point de restauration, dont chaque cause a été vérifiée avec des valeurs simulées.
- Le relevé des températures pendant une vraie partie.
- Une carte graphique AMD ou Intel, un SSD SATA, un PC portable, Windows 10.
