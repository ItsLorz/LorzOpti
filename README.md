<div align="center">

<img src="docs/banniere.png" alt="OptiLorz" width="100%">

# OptiLorz

**L'optimiseur Windows pensé pour le jeu : expliqué, sauvegardé, réversible.**

[![Version](https://img.shields.io/github/v/release/ItsLorz/LorzOpti?label=version&color=7c3aed)](https://github.com/ItsLorz/LorzOpti/releases/latest)
[![Téléchargements](https://img.shields.io/github/downloads/ItsLorz/LorzOpti/total?label=t%C3%A9l%C3%A9chargements&color=6366f1)](https://github.com/ItsLorz/LorzOpti/releases)
[![Licence](https://img.shields.io/github/license/ItsLorz/LorzOpti?label=licence&color=22c55e)](LICENSE)
![Windows 10 et 11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078d4)
[![Discord](https://img.shields.io/badge/Discord-rejoindre-5865f2?logo=discord&logoColor=white)](https://discord.gg/p2cSqDW8uQ)

[**Télécharger**](https://github.com/ItsLorz/LorzOpti/releases/latest) · [Fonctionnalités](#-fonctionnalités) · [Sécurité](#-sécurité--transparence) · [FAQ](#-faq) · [Discord](https://discord.gg/p2cSqDW8uQ)

</div>

---

OptiLorz analyse votre PC, propose des réglages adaptés à votre matériel et explique ce que chacun change vraiment. Un seul fichier, `OptiLorz.exe` : pas d'installation, pas de compte, pas de publicité.

**Aucun gain de FPS n'est promis.** Le résultat dépend de votre PC et de vos jeux. Le score note la configuration de Windows, pas les performances en jeu.

## 📸 Captures

| Accueil | Gaming & FPS |
|:---:|:---:|
| ![Accueil](docs/captures/accueil.png) | ![Gaming et FPS](docs/captures/gaming.png) |
| **Optimisation Windows** | **Mode performance** |
| ![Optimisation Windows](docs/captures/optimisation.png) | ![Mode performance](docs/captures/performance.png) |
| **Nettoyage** | **Restauration** |
| ![Nettoyage](docs/captures/nettoyage.png) | ![Restauration](docs/captures/restauration.png) |

## ✨ Fonctionnalités

| | Page | Ce qu'elle fait |
|:---:|---|---|
| 🏠 | **Accueil** | Suivi en direct, score sur 100 en 10 critères et bouton **OPTIMISER MON PC** |
| 🔍 | **Diagnostic PC** | Processeur, carte graphique, mémoire, santé des disques, écrans et protections Windows |
| ⚙️ | **Optimisation Windows** | Réglages sécurisés ou avancés, programmes au démarrage, tâches planifiées |
| 🎮 | **Gaming & FPS** | Game Booster, Mode Jeu, jeux fenêtrés, planification GPU, accélération de la souris |
| 📦 | **Mes Apps** | Recherche, tri, ouverture du dossier et désinstallation, avec les composants Windows verrouillés |
| ⚡ | **Mode performance** | Profil d'alimentation **OPTILORZ ULTRA PERFORMANCE** |
| 🧹 | **Nettoyage** | Fichiers temporaires et caches cachés, avec la taille affichée avant suppression |
| ↩️ | **Restauration** | Historique complet, annulation réglage par réglage ou en une fois |
| 🎨 | **Paramètres** | Thèmes, fond d'écran, sons, animations, mises à jour |

### 🧠 Adapté à votre processeur

OptiLorz reconnaît les processeurs Intel hybrides (cœurs P et E), Intel classiques, AMD Ryzen et Ryzen X3D. Sur un X3D à deux blocs de cœurs, il laisse Windows et le pilote AMD choisir le bon bloc.

### 🚀 Game Booster

Quand un jeu de votre liste démarre, il passe en priorité Haute et le profil de performance s'active. Tout revient à l'état initial à la fermeture. OptiLorz n'injecte rien dans le jeu et ne lit pas sa mémoire. Si un anti-triche refuse le changement de priorité, OptiLorz n'insiste pas. Si Process Lasso, ParkControl ou Razer Cortex est ouvert, il vous prévient du conflit.

## 📥 Utilisation

1. **Téléchargez** `OptiLorz.exe` depuis la [dernière Release](https://github.com/ItsLorz/LorzOpti/releases/latest).
2. **Lancez-le** et cliquez sur **ANALYSER MON PC**. L'analyse ne modifie rien.
3. **Choisissez** vos réglages, puis validez. Chacun s'annule depuis **Restauration**.

**Compatibilité :** Windows 10 (1809 ou plus récent) et Windows 11, 64 bits.

## 🔒 Sécurité & Transparence

- **Réversible.** Les valeurs d'origine sont sauvegardées avant chaque réglage. Un point de restauration Windows est proposé, et obligatoire pour les réglages avancés.
- **Droits limités.** Les droits administrateur ne sont demandés que pour les actions qui l'exigent.
- **Aucune télémétrie.** La seule connexion va vers GitHub, quand vous vérifiez les mises à jour.
- **Vérifiable.** Le code est public et l'EXE est compilé par GitHub Actions. Son empreinte SHA-256 est publiée avec chaque version.

> [!NOTE]
> **Pourquoi Windows affiche-t-il un avertissement ?**
> OptiLorz n'est pas signé, car un certificat est payant. SmartScreen signale les fichiers non signés et peu téléchargés : ce n'est pas une détection de virus. Avant de cliquer sur « Informations complémentaires », puis « Exécuter quand même », [vérifiez l'empreinte du fichier](SECURITY.md#vérifier-votre-téléchargement).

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

OptiLorz ne touche jamais au BIOS, aux tensions ni aux fréquences, et n'installe ni ne remplace aucun pilote. Une seule option, avancée et facultative, passe par le pilote NVIDIA : « Performances maximales » pour un jeu précis, comme dans le Panneau de configuration NVIDIA.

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

Page **Restauration**, puis **RESTAURER LES PARAMÈTRES INITIAUX**. Faites-le avant de supprimer OptiLorz. Un nettoyage ou une désinstallation ne peut pas être annulé.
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
