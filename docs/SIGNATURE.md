# Code signing policy

[Français](#en-français)

**Status: `OptiLorz.exe` is not signed yet.** An application to the free programme for open source projects of the SignPath Foundation is being prepared. This page describes the rules that will apply if it is accepted. Until then, check the [SHA-256 fingerprint and the build attestation](../SECURITY.md#vérifier-votre-téléchargement).

## Roles

| Role | Member |
|---|---|
| Committers and reviewers | [ItsLorz](https://github.com/ItsLorz) |
| Approvers | [ItsLorz](https://github.com/ItsLorz) |

## Rules

- Only `OptiLorz.exe`, built from this repository by [GitHub Actions](../.github/workflows/release.yml), may be signed. No file built on a personal computer.
- Every signing request is approved by hand, for a published version.
- Changes proposed by other people are reviewed before they are merged.
- Members use two-factor authentication on GitHub and SignPath.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

| Your action | Connection |
|---|---|
| "Check for updates" | GitHub ([privacy](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)) |
| "Update my apps" | Microsoft's `winget` tool, then the publishers' servers ([privacy](https://privacy.microsoft.com/privacystatement)) |

## Changes to Windows and removal

OptiLorz shows every change before making it and saves the original value. To remove it, open **Safety & Settings**, choose **Put everything back**, turn off Game Mode, **Start OptiLorz with Windows** and **Desktop icon**, then delete `OptiLorz.exe` and the `%LOCALAPPDATA%\OptiLorz` folder.

---

## En français

**État : `OptiLorz.exe` n'est pas encore signé.** Une demande au programme gratuit de la SignPath Foundation pour les projets open source est en préparation. Cette page décrit les règles qui s'appliqueront si elle est acceptée.

- Seul l'EXE compilé par GitHub Actions depuis ce dépôt pourra être signé, jamais un fichier compilé sur un PC personnel.
- Chaque signature sera approuvée à la main par [ItsLorz](https://github.com/ItsLorz), pour une version publiée.
- OptiLorz ne se connecte que lorsque vous le demandez : à GitHub pour ses mises à jour, à Microsoft et aux éditeurs pour celles de vos applications.
- Pour le retirer : **Sécurité & Réglages**, **Tout remettre comme avant**, désactivez le Mode Jeu, **Lancer OptiLorz au démarrage** et **Icône sur le Bureau**, puis supprimez `OptiLorz.exe` et le dossier `%LOCALAPPDATA%\OptiLorz`.
