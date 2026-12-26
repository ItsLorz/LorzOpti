# Sécurité

## Signaler une faille

**N'ouvrez pas d'issue publique pour une faille de sécurité.**

1. Ouvrez l'onglet **Security** du dépôt, puis [**Report a vulnerability**](https://github.com/ItsLorz/LorzOpti/security/advisories/new).
2. Si ce bouton n'est pas disponible, demandez un contact privé à un administrateur sur le [Discord](https://discord.gg/p2cSqDW8uQ), sans décrire la faille en public.

Indiquez la version d'OptiLorz, celle de Windows, les étapes pour reproduire le problème et ce qu'il permet de faire.

## Versions suivies

| Version | Corrections de sécurité |
|---|---|
| Dernière version publiée | Oui |
| Versions précédentes | Non, mettez à jour |

## Vérifier votre téléchargement

Téléchargez OptiLorz **uniquement** depuis la [page des Releases](https://github.com/ItsLorz/LorzOpti/releases).

À partir de la version 2.0.0, chaque Release contient `OptiLorz.exe` et `OptiLorz.exe.sha256`. Dans PowerShell, depuis le dossier du téléchargement :

```powershell
(Get-FileHash .\OptiLorz.exe -Algorithm SHA256).Hash
```

Le résultat doit être identique à l'empreinte de la Release (majuscules et minuscules sans importance).

L'EXE est compilé par GitHub Actions. Avec [GitHub CLI](https://cli.github.com), vous pouvez vérifier qu'il provient bien de ce dépôt :

```powershell
gh attestation verify .\OptiLorz.exe --repo ItsLorz/LorzOpti
```

L'EXE n'est pas encore signé ([politique de signature](docs/SIGNATURE.md)) : Windows SmartScreen peut donc afficher un avertissement. Si votre **antivirus** bloque le fichier, ne le désactivez pas : vérifiez l'empreinte, puis ouvrez une issue.

## Ce qu'OptiLorz ne fait jamais

- Désactiver ou affaiblir Microsoft Defender, le pare-feu, Windows Update ou l'intégrité de la mémoire.
- Modifier le BIOS, les tensions ou les fréquences, installer ou remplacer un pilote.
- Changer un réglage du pilote NVIDIA ou AMD sans votre accord. Les options proposées sont celles du Panneau de configuration NVIDIA et d'AMD Software. Elles passent par les interfaces officielles NvAPI et ADLX, demandent un point de restauration et sont réversibles.
- Injecter du code dans un jeu, lire sa mémoire ou contourner un anti-triche.
- Envoyer des données personnelles, des statistiques d'usage ou de la publicité.

## Droits administrateur

OptiLorz s'ouvre sans droits administrateur. Lorsqu'une action l'exige, Windows demande votre accord et une seconde instance effectue cette action. Elle n'accepte qu'une liste fermée d'opérations, puis s'arrête.

## Connexions réseau

OptiLorz ne se connecte que lorsque vous le demandez :

| Votre action | Connexion |
|---|---|
| « Vérifier les mises à jour » | L'API et les fichiers de Release de GitHub |
| « Mettre à jour mes applications » | `winget`, l'outil de Microsoft : ses serveurs, puis ceux des éditeurs des applications choisies |

`winget` contrôle l'empreinte de chaque fichier avant de l'installer. Le bouton Discord ouvre simplement votre navigateur.
