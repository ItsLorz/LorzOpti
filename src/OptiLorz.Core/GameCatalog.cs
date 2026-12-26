namespace OptiLorz.Core;

public sealed record KnownGame(string Executable, string Name);

/// <summary>Jeux reconnus par le nom exact de leur exécutable. Les lanceurs (Steam, Epic, Battle.net) n'en font volontairement pas partie.</summary>
public static class GameCatalog
{
    public static IReadOnlyList<KnownGame> All { get; } = Parse("""
        cs2.exe|Counter-Strike 2
        VALORANT-Win64-Shipping.exe|Valorant
        League of Legends.exe|League of Legends
        FortniteClient-Win64-Shipping.exe|Fortnite
        RocketLeague.exe|Rocket League
        r5apex.exe|Apex Legends
        r5apex_dx12.exe|Apex Legends
        GTA5.exe|Grand Theft Auto V
        GTA5_Enhanced.exe|Grand Theft Auto V
        RDR2.exe|Red Dead Redemption 2
        Overwatch.exe|Overwatch 2
        RainbowSix.exe|Rainbow Six Siege
        RainbowSix_Vulkan.exe|Rainbow Six Siege
        cod.exe|Call of Duty
        bf6.exe|Battlefield 6
        BF2042.exe|Battlefield 2042
        bfv.exe|Battlefield V
        bf1.exe|Battlefield 1
        TslGame.exe|PUBG: Battlegrounds
        EscapeFromTarkov.exe|Escape from Tarkov
        RustClient.exe|Rust
        DayZ_x64.exe|DayZ
        arma3_x64.exe|Arma 3
        HuntGame.exe|Hunt: Showdown
        Discovery.exe|The Finals
        helldivers2.exe|Helldivers 2
        Marvel-Win64-Shipping.exe|Marvel Rivals
        DeadByDaylight-Win64-Shipping.exe|Dead by Daylight
        destiny2.exe|Destiny 2
        Warframe.x64.exe|Warframe
        dota2.exe|Dota 2
        FallGuys_client_game.exe|Fall Guys
        RobloxPlayerBeta.exe|Roblox
        Minecraft.Windows.exe|Minecraft
        Among Us.exe|Among Us
        Terraria.exe|Terraria
        Stardew Valley.exe|Stardew Valley
        Palworld-Win64-Shipping.exe|Palworld
        FC25.exe|EA Sports FC 25
        FC26.exe|EA Sports FC 26
        NBA2K25.exe|NBA 2K25
        F1_24.exe|F1 24
        F1_25.exe|F1 25
        ForzaHorizon5.exe|Forza Horizon 5
        AC2-Win64-Shipping.exe|Assetto Corsa Competizione
        AssettoCorsa.exe|Assetto Corsa
        BeamNG.drive.x64.exe|BeamNG.drive
        eurotrucks2.exe|Euro Truck Simulator 2
        Cyberpunk2077.exe|Cyberpunk 2077
        eldenring.exe|Elden Ring
        nightreign.exe|Elden Ring Nightreign
        witcher3.exe|The Witcher 3
        bg3.exe|Baldur's Gate 3
        bg3_dx11.exe|Baldur's Gate 3
        HogwartsLegacy.exe|Hogwarts Legacy
        Starfield.exe|Starfield
        SkyrimSE.exe|Skyrim
        Fallout4.exe|Fallout 4
        MonsterHunterWilds.exe|Monster Hunter Wilds
        MonsterHunterWorld.exe|Monster Hunter: World
        SandFall-Win64-Shipping.exe|Clair Obscur: Expedition 33
        b1-Win64-Shipping.exe|Black Myth: Wukong
        GenshinImpact.exe|Genshin Impact
        StarRail.exe|Honkai: Star Rail
        ZenlessZoneZero.exe|Zenless Zone Zero
        Wow.exe|World of Warcraft
        Diablo IV.exe|Diablo IV
        PathOfExile.exe|Path of Exile
        PathOfExileSteam.exe|Path of Exile
        ffxiv_dx11.exe|Final Fantasy XIV
        StarCitizen.exe|Star Citizen
        SatisfactoryGameSteam-Win64-Shipping.exe|Satisfactory
        factorio.exe|Factorio
        Cities2.exe|Cities: Skylines II
        CivilizationVI_DX12.exe|Civilization VI
        SoTGame.exe|Sea of Thieves
        """);

    /// <summary>Programmes qu'une erreur d'ajout ne doit jamais faire traiter comme un jeu.</summary>
    private static readonly HashSet<string> NeverGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "dwm.exe", "csrss.exe", "winlogon.exe", "wininit.exe", "services.exe", "lsass.exe", "smss.exe", "svchost.exe", "system", "taskmgr.exe",
        "msmpeng.exe", "audiodg.exe", "OptiLorz.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "WindowsTerminal.exe", "ApplicationFrameHost.exe",
        "SearchHost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "steam.exe", "steamwebhelper.exe", "EpicGamesLauncher.exe", "Battle.net.exe",
        "RiotClientServices.exe", "RiotClientUx.exe", "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "Discord.exe"
    };

    /// <summary>null si l'exécutable peut être ajouté à la liste des jeux.</summary>
    public static string? RefuseReason(string path)
    {
        var name = Path.GetFileName(path);
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return L.T("Choisissez le fichier .exe du jeu.");
        if (NeverGames.Contains(name)) return L.T("Ce programme n'est pas un jeu.");
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return path.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ? L.T("Ce programme fait partie de Windows.") : null;
    }

    /// <summary>Nom du jeu si cet exécutable doit être pris en charge, sinon null.</summary>
    /// <param name="added">Chemins complets ou noms de fichiers ajoutés par l'utilisateur.</param>
    public static string? Match(string path, IEnumerable<string> added, IEnumerable<string> excluded)
    {
        if (RefuseReason(path) is not null) return null;
        var name = Path.GetFileName(path);
        bool Same(string entry) => entry.Equals(entry.Contains('\\') ? path : name, StringComparison.OrdinalIgnoreCase);
        if (added.Any(Same)) return All.FirstOrDefault(g => g.Executable.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name ?? Path.GetFileNameWithoutExtension(name);
        if (excluded.Any(Same)) return null;
        return All.FirstOrDefault(g => g.Executable.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    private static List<KnownGame> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('|')).Select(p => new KnownGame(p[0], p[1])).ToList();
}

/// <summary>Logiciels qui gèrent eux aussi les priorités : deux gestionnaires se corrigeraient l'un l'autre.</summary>
public static class BoosterConflicts
{
    private static readonly Dictionary<string, string> Tools = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ProcessLasso"] = "Process Lasso", ["ProcessGovernor"] = "Process Lasso", ["ParkControl"] = "ParkControl", ["RazerCortex"] = "Razer Cortex", ["CortexLauncherService"] = "Razer Cortex"
    };

    /// <summary>Vrai si un autre logiciel ouvert règle lui-même les priorités. ParkControl ne gère que l'alimentation.</summary>
    public static bool ManagesPriorities(IEnumerable<string> runningProcesses) => Find(runningProcesses).Any(t => t != "ParkControl");

    public static IReadOnlyList<string> Find(IEnumerable<string> runningProcesses) =>
        runningProcesses.Select(p => Tools.GetValueOrDefault(p)).OfType<string>().Distinct().ToList();
}
