# Tests de la version 2.4.0

PC de test : Windows 11 Pro, i5-13400F, RTX 4060 Ti, 16 Go de RAM. 26 décembre 2026.

| Vérification | Résultat |
|---|---|
| Tests automatiques | 279 sur 279, dont 20 avec le vrai Windows |
| Traduction | Un test vérifie que chaque texte du code et des écrans a sa version anglaise |
| Changement de langue | Fermeture et réouverture en anglais essayées, puis toutes les pages parcourues |
| Mises à jour des applications | Recherche faite avec le vrai winget : 14 trouvées sur ce PC. Installations simulées |
| Icône près de l'horloge | Présente, menu et ouverture essayés, avec un faux jeu détecté et boosté |
| Démarrage sécurisé et puce TPM | Lus sur le vrai PC |

| Consommation mesurée | 2.3.0 ou avant | 2.4.0 |
|---|---|---|
| Accueil au premier plan | 2,5 % d'un cœur | 2,2 % d'un cœur |
| Accueil derrière une autre fenêtre | Non mesuré | 0,1 % d'un cœur |
| Mode Jeu en attente | 59 Mo (2.2.0) | 9 à 26 Mo selon le moment, 0 % |

L'interface a été essayée sur une copie isolée : faux registre, faux Bureau et données séparées.

## Non testé en conditions réelles

- L'installation d'une mise à jour par winget depuis OptiLorz.
- Le menu de l'icône en anglais, et un Windows installé dans une autre langue que le français.
- Les conseils par jeu dans les jeux eux-mêmes : ils viennent des guides des éditeurs et de règles générales.
- Une carte graphique AMD ou Intel, un PC portable, Windows 10.
