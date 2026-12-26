<div align="center">

<img src="docs/banniere.png" alt="OptiLorz" width="100%">

# OptiLorz

**L'optimiseur Windows pensé pour le jeu : expliqué, sauvegardé, réversible.**

[![Version](https://img.shields.io/github/v/release/ItsLorz/LorzOpti?label=version&color=7c3aed)](https://github.com/ItsLorz/LorzOpti/releases/latest)
[![Téléchargements](https://img.shields.io/github/downloads/ItsLorz/LorzOpti/total?label=t%C3%A9l%C3%A9chargements&color=6366f1)](https://github.com/ItsLorz/LorzOpti/releases)
[![Licence](https://img.shields.io/github/license/ItsLorz/LorzOpti?label=licence&color=22c55e)](LICENSE)
![Windows 10 et 11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078d4)
[![Discord](https://img.shields.io/badge/Discord-rejoindre-5865f2?logo=discord&logoColor=white)](https://discord.gg/p2cSqDW8uQ)

[**Télécharger**](https://github.com/ItsLorz/LorzOpti/releases/latest) · [**English**](README.en.md) · [Fonctionnalités](#-fonctionnalités) · [Sécurité](#-sécurité--transparence) · [FAQ](#-faq) · [Discord](https://discord.gg/p2cSqDW8uQ)

</div>

---

OptiLorz analyse votre PC, propose des réglages adaptés à votre matériel et explique ce que chacun change vraiment. Un seul fichier, `OptiLorz.exe` : pas d'installation, pas de compte, pas de publicité.

**Aucun gain de FPS n'est promis.** Le résultat dépend de votre PC et de vos jeux. Le score note la configuration de Windows, pas les performances en jeu.

## 📸 Captures

| Accueil | Températures |
|:---:|:---:|
| ![Accueil](docs/captures/accueil.png) | ![Températures en direct](docs/captures/temperatures.png) |
| **Résultat en un clic** | **Un problème expliqué** |
| ![Résultat de l'optimisation](docs/captures/resultat.png) | ![Cause et solution d'une erreur](docs/captures/erreur.png) |
| **Mode Jeu** | **Conseils par jeu** |
| ![Mode Jeu](docs/captures/mode-jeu.png) | ![Conseils pour Valorant](docs/captures/conseils.png) |

## ✨ Fonctionnalités

| | Onglet | Ce qu'il fait |
|:---:|---|---|
| 🏠 | **Accueil** | L'état de votre PC, le bouton **Optimiser mon PC**, le nettoyage des fichiers inutiles et les **températures en direct** |
| 🎮 | **Mode Jeu** | Un interrupteur qui règle Windows pour le jeu et s'occupe de chaque partie, avec des **conseils par jeu** |
| 📦 | **Mes Apps** | Recherche, **mises à jour**, ouverture du dossier et désinstallation, avec les composants Windows protégés |
| 🛡️ | **Sécurité & Réglages** | **Tout remettre comme avant**, mises à jour, thème, **langue** (français ou anglais), démarrage, icône sur le Bureau, animations et sons |

**Envie de tout voir ?** Le **mode avancé**, en bas de Sécurité & Réglages, réunit le diagnostic complet, les réglages un par un, les programmes au démarrage, les tâches planifiées, le profil d'alimentation **OPTILORZ ULTRA PERFORMANCE**, le nettoyage détaillé et l'historique.

### 🧠 Adapté à votre processeur

OptiLorz reconnaît les processeurs Intel hybrides (cœurs P et E), Intel classiques, AMD Ryzen et Ryzen X3D. Sur un X3D à deux blocs de cœurs, il laisse Windows et le pilote AMD choisir le bon bloc.

### 🚀 Mode Jeu

À l'activation, OptiLorz règle Windows pour le jeu et crée son profil de performance. Ensuite, quand un jeu de votre liste démarre, il passe en priorité Haute, le profil s'active, les programmes trop gourmands sont freinés et les applications que vous avez choisies se ferment. À la fermeture du jeu, les priorités et l'alimentation reviennent à la normale et vos applications se rouvrent. Désactiver l'interrupteur remet vos réglages d'avant. OptiLorz n'injecte rien dans le jeu et ne lit pas sa mémoire. Si un anti-triche refuse le changement de priorité, OptiLorz n'insiste pas. Si Process Lasso, ParkControl ou Razer Cortex est ouvert, il vous prévient du conflit. Tant que Process Lasso ou Razer Cortex tourne, OptiLorz ne freine aucun programme.

En attente, il utilise moins de 30 Mo de mémoire et aucun processeur mesurable. Son icône se trouve près de l'horloge, dans les icônes cachées. Tant qu'il est activé, il se relance avec Windows, sans ouvrir de fenêtre.

### 🎯 Conseils par jeu

La fiche d'un jeu peut aussi régler le **pilote graphique** en un bouton : pour ce jeu seulement avec NVIDIA, pour tous vos jeux avec AMD. Le côté AMD est **en essai** : il n'a pas encore été vérifié sur une vraie carte Radeon.

Cliquez sur un jeu pour voir les réglages à choisir dans son menu, avec la raison de chacun. Pour les jeux dont l'anti-triche l'exige, OptiLorz indique si le démarrage sécurisé et la puce TPM sont actifs. Il ne lit et ne modifie aucun fichier de jeu.

### 🔄 Mises à jour de vos applications

Mes Apps peut chercher les nouvelles versions de vos logiciels avec winget, l'outil officiel de Microsoft, puis installer celles que vous choisissez. Les pilotes ne sont jamais proposés. OptiLorz ne peut pas revenir à l'ancienne version d'une application.

### 🌡️ Températures

La carte graphique et le SSD sont lus par Windows, sans pilote ni droits administrateur. Windows ne donne pas la température du processeur aux applications : OptiLorz l'affiche si Core Temp ou MSI Afterburner est ouvert. Avec le Mode Jeu, la température la plus haute de votre dernière partie est gardée sur votre PC.

### 💬 Des erreurs expliquées

Quand Windows refuse une action, OptiLorz dit pourquoi et comment corriger. Un rapport sans donnée personnelle peut être copié pour demander de l'aide.

## 📥 Utilisation

1. **Téléchargez** `OptiLorz.exe` depuis la [dernière Release](https://github.com/ItsLorz/LorzOpti/releases/latest).
2. **Lancez-le.** Il vérifie votre PC sans rien modifier.
3. Cliquez sur **Optimiser mon PC**. Pour choisir vous-même, ouvrez d'abord **Voir les détails techniques**.

**Compatibilité :** Windows 10 (1809 ou plus récent) et Windows 11, 64 bits.

## 🔒 Sécurité & Transparence

- **Réversible.** Les valeurs d'origine sont sauvegardées avant chaque réglage. Un point de restauration Windows est proposé, et obligatoire pour les réglages avancés.
- **Droits limités.** Les droits administrateur ne sont demandés que pour les actions qui l'exigent.
- **Aucune télémétrie.** OptiLorz ne se connecte que si vous le demandez : à GitHub pour ses propres mises à jour, à Microsoft et aux éditeurs pour celles de vos applications.
- **Vérifiable.** Le code est public et l'EXE est compilé par GitHub Actions. Son empreinte SHA-256 est publiée avec chaque version.

> [!NOTE]
> **Pourquoi Windows affiche-t-il un avertissement ?**
> OptiLorz n'est pas encore signé ([Code signing policy](docs/SIGNATURE.md)). SmartScreen signale les fichiers non signés et peu téléchargés : ce n'est pas une détection de virus. Avant de cliquer sur « Informations complémentaires », puis « Exécuter quand même », [vérifiez l'empreinte du fichier](SECURITY.md#vérifier-votre-téléchargement).

### 🚫 Ce qu'OptiLorz refuse de faire

| Fausse astuce | Pourquoi c'est non |
|---|---|
| Désactiver Defender ou le pare-feu | PC vulnérable, pour un gain généralement imperceptible |
| Couper Windows Update | Les failles connues restent ouvertes |
| Désactiver l'intégrité de la mémoire | Une protection du noyau en moins |
| Nettoyer le registre | Aucun effet mesurable, risque de casser un logiciel |
| Désactiver des services en masse | Peut casser le Wi-Fi, l'impression ou les anti-triches |
| Désactiver SysMain ou vider Prefetch | Ralentit les lancements suivants |
| Supprimer le fichier d'échange | Fermeture brutale de certains jeux |
| Forcer HPET ou modifier `bcdedit` | Dégrade souvent la régularité des images |
| Modifier TCP pour « baisser le ping » | Pas d'effet démontré en jeu |

OptiLorz ne touche jamais au BIOS, aux tensions ni aux fréquences, et n'installe ni ne remplace aucun pilote. Avec votre accord, il peut changer quelques options du pilote graphique, les mêmes que dans le Panneau de configuration NVIDIA ou AMD Software : synchronisation verticale, limite de FPS, faible latence et, en option avancée, alimentation maximale NVIDIA. La valeur d'origine est toujours sauvegardée.

## ❓ FAQ

<details>
<summary><b>Vais-je gagner des FPS ?</b></summary>

Peut-être, surtout si des programmes en arrière-plan ou un mode d'économie d'énergie freinent votre PC. Sur une machine déjà bien réglée, la différence peut être nulle.
</details>

<details>
<summary><b>Est-ce compatible avec les anti-triches ?</b></summary>

OptiLorz n'utilise que des fonctions standard de Windows et ne touche pas aux fichiers des jeux. Aucun éditeur d'anti-triche ne l'a toutefois certifié.
</details>

<details>
<summary><b>Comment tout annuler ?</b></summary>

Onglet **Sécurité & Réglages**, puis **Tout remettre comme avant**. Faites-le avant de supprimer OptiLorz. Un nettoyage ou une désinstallation ne peut pas être annulé.
</details>

<details>
<summary><b>Pourquoi la température du processeur est-elle vide ?</b></summary>

Il faudrait installer un pilote au cœur de Windows. OptiLorz s'y refuse : ce genre de pilote peut affaiblir la sécurité et gêner les anti-triches. Ouvrez Core Temp ou MSI Afterburner, et la température s'affichera.
</details>

<details>
<summary><b>« Windows n'a pas pu créer de point de restauration », que faire ?</b></summary>

Le plus souvent, la protection du système est désactivée. La fenêtre d'OptiLorz donne la cause et les étapes. Vous pouvez aussi continuer avec la sauvegarde d'OptiLorz, sauf pour un réglage avancé.
</details>

<details>
<summary><b>Où sont mes sauvegardes ?</b></summary>

Dans `%LOCALAPPDATA%\OptiLorz`. Ne supprimez pas ce dossier tant que des réglages sont actifs.
</details>

<details>
<summary><b>Mon antivirus bloque le fichier, que faire ?</b></summary>

Ne désactivez pas votre antivirus. Vérifiez l'empreinte du fichier, puis [ouvrez une issue](https://github.com/ItsLorz/LorzOpti/issues/new/choose).
</details>

## 🛠️ Compiler le projet

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0), sous Windows :

```powershell
dotnet publish src/OptiLorz.App -c Release -o Publish -p:DebugType=none
```

`publier.ps1` lance d'abord tous les tests. Certains créent puis suppriment un profil d'alimentation et une clé de registre d'essai sur votre PC.

| Dossier | Rôle |
|---|---|
| `src/OptiLorz.Models` | Données |
| `src/OptiLorz.Core` | Règles : catalogue, score, protections, opérations autorisées |
| `src/OptiLorz.Infrastructure` | Accès à Windows |
| `src/OptiLorz.Services` | Diagnostic, réglages, restauration, nettoyage, applications |
| `src/OptiLorz.App` | Interface |
| `Tests/OptiLorz.Tests` | Tests automatiques |

## 🤝 Participer

Un bug ou une idée ? [Ouvrez une issue](https://github.com/ItsLorz/LorzOpti/issues/new/choose) ou passez sur le [Discord](https://discord.gg/p2cSqDW8uQ). Pour une faille, suivez [SECURITY.md](SECURITY.md). Les nouveautés sont dans le [journal des versions](CHANGELOG.md).

## 📄 Licence

[MIT](LICENSE). OptiLorz n'est affilié ni à Microsoft, ni à Intel, AMD ou NVIDIA.
