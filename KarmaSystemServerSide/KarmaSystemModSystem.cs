using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace KarmaSystemServerSide;

public enum EnumKarmaLevel
{
	Divine,
	White,
	Blue,
	Green,
	Yellow,
	Red,
	Black
}

public class KarmaSystemModSystem : ModSystem
{
    private ICoreAPI api;
    private ICoreServerAPI sapi;
    private Dictionary<string, int> playerKarmaPoints = new Dictionary<string, int>();

    private readonly Dictionary<EnumKarmaLevel, string> karmaNames = new Dictionary<EnumKarmaLevel, string>
    {
        { EnumKarmaLevel.Divine, "[Божественный]" },
        { EnumKarmaLevel.White, "[Святой]" },
        { EnumKarmaLevel.Blue, "[Добрый]" },
        { EnumKarmaLevel.Green, "[Нейтральный]" },
        { EnumKarmaLevel.Yellow, "[Неприятный]" },
        { EnumKarmaLevel.Red, "[Злой]" },
        { EnumKarmaLevel.Black, "[Темный]" }
    };

    private readonly Dictionary<EnumKarmaLevel, string> karmaColors = new Dictionary<EnumKarmaLevel, string>();

    private readonly Dictionary<EnumKarmaLevel, string> defaultKarmaColors = new Dictionary<EnumKarmaLevel, string>
    {
        { EnumKarmaLevel.Divine, "#A7FFEB" },
        { EnumKarmaLevel.White, "#64FFDA" },
        { EnumKarmaLevel.Blue, "#1DE9B6" },
        { EnumKarmaLevel.Green, "#00BFA5" },
        { EnumKarmaLevel.Yellow, "#00897B" },
        { EnumKarmaLevel.Red, "#00695C" },
        { EnumKarmaLevel.Black, "#004D40" }
    };

    private bool harmonyPatchesApplied = false;

    public override void Start(ICoreAPI api)
    {
        this.api = api;
        Mod.Logger.Notification("Karma System Server Side loaded: " + api.Side);
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        Mod.Logger.Notification("Karma System Server Side - server initialized");

        LoadKarmaConfig();

        api.Event.PlayerJoin += OnPlayerJoin;
        api.Event.PlayerCreate += OnPlayerCreate;
        api.Event.PlayerDeath += OnPlayerDeath;
        api.Event.SaveGameLoaded += LoadKarmaData;
        api.Event.GameWorldSave += SaveKarmaData;
        api.Event.PlayerChat += OnPlayerChat;

        RegisterCommands();
    }

    public int GetPlayerKarmaPoints(string playerUID)
    {
        if (playerKarmaPoints.TryGetValue(playerUID, out var value))
        {
            return value;
        }
        return 0;
    }

    public EnumKarmaLevel GetPlayerKarma(string playerUID)
    {
        int points = GetPlayerKarmaPoints(playerUID);
        return GetKarmaLevelFromPoints(points);
    }

    public EnumKarmaLevel GetKarmaLevelFromPoints(int points)
    {
        if (points >= 2145) return EnumKarmaLevel.Divine;
        if (points >= 1290) return EnumKarmaLevel.White;
        if (points >= 435) return EnumKarmaLevel.Blue;
        if (points >= -432) return EnumKarmaLevel.Green;
        if (points >= -1287) return EnumKarmaLevel.Yellow;
        if (points >= -2142) return EnumKarmaLevel.Red;
        return EnumKarmaLevel.Black;
    }


    public void SetPlayerKarmaPoints(string playerUID, int points)
    {
        points = GameMath.Clamp(points, -3000, 3000);
        playerKarmaPoints[playerUID] = points;
        EnumKarmaLevel karmaLevel = GetKarmaLevelFromPoints(points);

        IPlayer player = sapi.World.PlayerByUid(playerUID);
        if (player?.Entity != null)
        {
            player.Entity.WatchedAttributes.SetInt("karmaPoints", points);
            player.Entity.WatchedAttributes.SetInt("karmaLevel", (int)karmaLevel);
            player.Entity.WatchedAttributes.MarkPathDirty("karmaPoints");
            player.Entity.WatchedAttributes.MarkPathDirty("karmaLevel");
            (player as IServerPlayer)?.BroadcastPlayerData(sendInventory: true);
        }

        Mod.Logger.Notification($"Player {player?.PlayerName} karma changed to {points} points ({karmaLevel})");
    }

    public void SetPlayerKarma(string playerUID, EnumKarmaLevel karma)
    {
        int middlePoints = GetMiddlePointsForLevel(karma);
        SetPlayerKarmaPoints(playerUID, middlePoints);
    }

    private int GetMiddlePointsForLevel(EnumKarmaLevel karma)
    {
        return karma switch
        {
            EnumKarmaLevel.Divine => 2145,
            EnumKarmaLevel.White => 1290,
            EnumKarmaLevel.Blue => 435,
            EnumKarmaLevel.Green => 0,
            EnumKarmaLevel.Yellow => -1287,
            EnumKarmaLevel.Red => -2142,
            EnumKarmaLevel.Black => -2145,
            _ => 0,
        };
    }

    public void ModifyKarma(string playerUID, int change)
    {
        int current = GetPlayerKarmaPoints(playerUID);
        int newPoints = current + change;
        SetPlayerKarmaPoints(playerUID, newPoints);
    }

    private void OnPlayerDeath(IServerPlayer victim, DamageSource damageSource)
    {
        var killerEntity = damageSource?.GetCauseEntity() as EntityPlayer;
        if (killerEntity?.Player != null && killerEntity.Player is IServerPlayer killer && killer.PlayerUID != victim.PlayerUID)
        {
            EnumKarmaLevel victimKarma = GetPlayerKarma(victim.PlayerUID);
            EnumKarmaLevel killerKarma = GetPlayerKarma(killer.PlayerUID);
            ModifyKarmaForKill(killer.PlayerUID, victimKarma, killerKarma);
            NotifyKarmaChange(killer, victim, victimKarma);
        }
    }

    private void ModifyKarmaForKill(string killerUID, EnumKarmaLevel victimKarma, EnumKarmaLevel killerKarma)
    {
        int karmaChange = 0;

        switch (victimKarma)
        {
            case EnumKarmaLevel.Divine:
                karmaChange = -150;
                if (killerKarma <= EnumKarmaLevel.Blue) karmaChange -= 50;
                break;
            case EnumKarmaLevel.White:
                karmaChange = -100;
                if (killerKarma <= EnumKarmaLevel.Blue) karmaChange -= 25;
                break;
            case EnumKarmaLevel.Blue:
                karmaChange = -75;
                break;
            case EnumKarmaLevel.Green:
                karmaChange = -50;
                break;
            case EnumKarmaLevel.Yellow:
                karmaChange = 25;
                break;
            case EnumKarmaLevel.Red:
                karmaChange = 50;
                break;
            case EnumKarmaLevel.Black:
                karmaChange = 100;
                if (killerKarma >= EnumKarmaLevel.Yellow) karmaChange += 25;
                break;
        }

        if (karmaChange != 0)
        {
            ModifyKarma(killerUID, karmaChange);
        }
    }

    private void NotifyKarmaChange(IServerPlayer killer, IServerPlayer victim, EnumKarmaLevel victimKarma)
    {
        EnumKarmaLevel killerKarma = GetPlayerKarma(killer.PlayerUID);
        string killerText = karmaNames[killerKarma] + " " + killer.PlayerName;
        string victimText = karmaNames[victimKarma] + " " + victim.PlayerName;

        killer.SendMessage(GlobalConstants.GeneralChatGroup,
            "Вы убили " + victimText + ". Ваша карма: " + karmaNames[killerKarma],
            EnumChatType.Notification);
        victim.SendMessage(GlobalConstants.GeneralChatGroup,
            "Вас убил " + killerText,
            EnumChatType.Notification);
    }

    private void OnPlayerCreate(IServerPlayer player)
    {
        SetPlayerKarmaPoints(player.PlayerUID, 0);
    }

    private void OnPlayerJoin(IServerPlayer player)
    {
        if (!playerKarmaPoints.ContainsKey(player.PlayerUID))
        {
            SetPlayerKarmaPoints(player.PlayerUID, 0);
        }
        //UpdatePlayerDisplayName(player);
    }

    private void UpdatePlayerDisplayName(IServerPlayer player)
    {
        EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
        string prefix = karmaNames[karma];
        player.Entity.WatchedAttributes.SetString("karmaPrefix", prefix);
        player.BroadcastPlayerData(sendInventory: true);
    }




    private void LoadKarmaData()
    {
        var data = sapi.WorldManager.SaveGame.GetData<Dictionary<string, int>>("playerKarmaPoints");
        if (data != null)
        {
            playerKarmaPoints = data;
            Mod.Logger.Notification($"Loaded {playerKarmaPoints.Count} player karma records");
        }
    }

    private void SaveKarmaData()
    {
        sapi.WorldManager.SaveGame.StoreData("playerKarmaPoints", playerKarmaPoints);
        Mod.Logger.Debug($"Saved {playerKarmaPoints.Count} player karma records");
    }

    public string GetKarmaName(EnumKarmaLevel karma)
    {
        return karmaNames.TryGetValue(karma, out var name) ? name : karmaNames[EnumKarmaLevel.Yellow];
    }

    public ICoreServerAPI GetServerAPI()
    {
        return sapi;
    }

    public bool IsServerSide()
    {
        return sapi != null;
    }


    private void RegisterCommands()
    {
        try
        {
            sapi.ChatCommands.Create("karma")
                .WithDescription("Управление системой кармы")
                .RequiresPrivilege(Privilege.chat)
                .BeginSubCommand("set")
                    .WithDescription("Установить карму игрока")
                    .WithArgs(sapi.ChatCommands.Parsers.Word("игрок"), sapi.ChatCommands.Parsers.Word("уровень"))
                    .HandleWith(OnSetKarmaCommand)
                    .RequiresPrivilege(Privilege.controlserver)
                .EndSubCommand()
                .BeginSubCommand("setpoints")
                    .WithDescription("Установить очки кармы игрока")
                    .WithArgs(sapi.ChatCommands.Parsers.Word("игрок"), sapi.ChatCommands.Parsers.Int("очки"))
                    .HandleWith(OnSetKarmaPointsCommand)
                    .RequiresPrivilege(Privilege.controlserver)
                .EndSubCommand()
                .BeginSubCommand("add")
                    .WithDescription("Добавить очки кармы игрока")
                    .WithArgs(sapi.ChatCommands.Parsers.Word("игрок"), sapi.ChatCommands.Parsers.Int("очки"))
                    .HandleWith(OnAddKarmaPointsCommand)
                    .RequiresPrivilege(Privilege.controlserver)
                .EndSubCommand()
                .BeginSubCommand("get")
                    .WithDescription("Получить карму игрока")
                    .WithArgs(sapi.ChatCommands.Parsers.OptionalWord("игрок"))
                    .HandleWith(OnGetKarmaCommand)
                    .RequiresPrivilege(Privilege.chat)
                .EndSubCommand()
                .BeginSubCommand("list")
                    .WithDescription("Список всех игроков и их кармы")
                    .HandleWith(OnListKarmaCommand)
                    .RequiresPrivilege(Privilege.chat)
                .EndSubCommand()
                .BeginSubCommand("color")
                    .WithDescription("Изменить цвет кармы")
                    .WithArgs(sapi.ChatCommands.Parsers.Word("уровень"), sapi.ChatCommands.Parsers.Word("цвет"))
                    .HandleWith(OnColorKarmaCommand)
                    .RequiresPrivilege(Privilege.controlserver)
                .EndSubCommand()
                .BeginSubCommand("colors")
                    .WithDescription("Показать все цвета кармы")
                    .HandleWith(OnListColorsCommand)
                    .RequiresPrivilege(Privilege.chat)
                .EndSubCommand()
                .BeginSubCommand("resetcolors")
                    .WithDescription("Сбросить цвета кармы к значениям по умолчанию")
                    .HandleWith(OnResetColorsCommand)
                    .RequiresPrivilege(Privilege.controlserver)
                .EndSubCommand();


        }
        catch (InvalidOperationException ex)
        {
            Mod.Logger.Warning("Karma command already registered: " + ex.Message);
        }
        catch (Exception ex)
        {
            Mod.Logger.Error("Error registering karma commands: " + ex.Message);
        }
    }

    private TextCommandResult OnSetKarmaCommand(TextCommandCallingArgs args)
    {
        string playerName = args[0] as string;
        string karmaLevel = args[1] as string;

        var player = sapi.World.AllOnlinePlayers.FirstOrDefault(p =>
            p.PlayerName.Equals(playerName, StringComparison.OrdinalIgnoreCase));
        if (player == null)
            return TextCommandResult.Error("Игрок не найден");

        if (Enum.TryParse<EnumKarmaLevel>(karmaLevel, true, out var karma))
        {
            SetPlayerKarma(player.PlayerUID, karma);
            int points = GetPlayerKarmaPoints(player.PlayerUID);
            return TextCommandResult.Success($"Карма игрока {playerName} установлена на {karma} ({points} очков)");
        }

        return TextCommandResult.Error("Неверный уровень кармы. Используйте: Divine, White, Blue, Green, Yellow, Red, Black");
    }

    private TextCommandResult OnGetKarmaCommand(TextCommandCallingArgs args)
    {

        if (string.IsNullOrWhiteSpace(args[0] as string))
        {
            var player = args.Caller.Player;

            EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
            int points = GetPlayerKarmaPoints(player.PlayerUID);

            string karmaName = karmaNames[karma];
            return TextCommandResult.Success($"Ваша карма: {karmaName} ({points} очков)");

        }
        else
        {
            string playerName = args[0] as string;

            var player = sapi.World.AllOnlinePlayers.FirstOrDefault(p =>
                p.PlayerName.Equals(playerName, StringComparison.OrdinalIgnoreCase));
            if (player == null)
                return TextCommandResult.Error("Игрок не найден");

            EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
            int points = GetPlayerKarmaPoints(player.PlayerUID);

            string karmaName = karmaNames[karma];
            return TextCommandResult.Success($"Карма игрока {playerName}: {karmaName} ({points} очков)");
        }

    }

    private TextCommandResult OnListKarmaCommand(TextCommandCallingArgs args)
    {
        string result = "Карма всех игроков:\n";
        var players = sapi.World.AllOnlinePlayers;

        foreach (var player in players)
        {
            EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
            int points = GetPlayerKarmaPoints(player.PlayerUID);
            string karmaName = karmaNames[karma];
            result += $"{player.PlayerName}: {karmaName} ({points} очков)\n";
        }

        return TextCommandResult.Success(result);
    }

    private TextCommandResult OnSetKarmaPointsCommand(TextCommandCallingArgs args)
    {
        string playerName = args[0] as string;
        int points = (int)args[1];

        var player = sapi.World.AllOnlinePlayers.FirstOrDefault(p =>
            p.PlayerName.Equals(playerName, StringComparison.OrdinalIgnoreCase));
        if (player == null)
            return TextCommandResult.Error("Игрок не найден");

        SetPlayerKarmaPoints(player.PlayerUID, points);
        EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
        return TextCommandResult.Success($"Очки кармы игрока {playerName} установлены на {points} ({karma})");
    }

    private TextCommandResult OnAddKarmaPointsCommand(TextCommandCallingArgs args)
    {
        string playerName = args[0] as string;
        int change = (int)args[1];

        var player = sapi.World.AllOnlinePlayers.FirstOrDefault(p =>
            p.PlayerName.Equals(playerName, StringComparison.OrdinalIgnoreCase));
        if (player == null)
            return TextCommandResult.Error("Игрок не найден");

        ModifyKarma(player.PlayerUID, change);
        EnumKarmaLevel karma = GetPlayerKarma(player.PlayerUID);
        int points = GetPlayerKarmaPoints(player.PlayerUID);
        return TextCommandResult.Success($"Карма игрока {playerName} изменена на {change:+0;-0} очков. Текущая: {karma} ({points} очков)");
    }

    private void OnPlayerChat(IServerPlayer byPlayer, int channelId, ref string msg, ref string data, BoolRef consumed)
    {
        try
        {
            EnumKarmaLevel playerKarma = GetPlayerKarma(byPlayer.PlayerUID);
            string karmaColor = karmaColors[playerKarma];
            
            string playerNamePattern = $"{byPlayer.PlayerName}:";
            string coloredPlayerName = $"<font color=\"{karmaColor}\">{byPlayer.PlayerName}</font>:";
            
            msg = msg.Replace(playerNamePattern, coloredPlayerName);
        }
        catch (Exception ex)
        {
            Mod.Logger.Error($"Error in OnPlayerChat: {ex}");
        }
    }

    private void LoadKarmaConfig()
    {
        try
        {
            KarmaConfig config = sapi.LoadModConfig<KarmaConfig>("karmacolors.json");
            if (config?.KarmaColors != null)
            {
                foreach (var level in Enum.GetValues<EnumKarmaLevel>())
                {
                    string levelName = level.ToString();
                    if (config.KarmaColors.ContainsKey(levelName))
                    {
                        karmaColors[level] = config.KarmaColors[levelName];
                    }
                    else
                    {
                        karmaColors[level] = defaultKarmaColors[level];
                    }
                }
            }
            else
            {
                foreach (var kvp in defaultKarmaColors)
                {
                    karmaColors[kvp.Key] = kvp.Value;
                }
                SaveKarmaConfig();
            }
            Mod.Logger.Notification($"Loaded karma colors configuration");
        }
        catch (Exception ex)
        {
            Mod.Logger.Error("Failed loading karma colors config, using defaults: " + ex.Message);
            foreach (var kvp in defaultKarmaColors)
            {
                karmaColors[kvp.Key] = kvp.Value;
            }
        }
    }

    private void SaveKarmaConfig()
    {
        try
        {
            var config = new KarmaConfig();
            foreach (var kvp in karmaColors)
            {
                config.KarmaColors[kvp.Key.ToString()] = kvp.Value;
            }
            sapi.StoreModConfig(config, "karmacolors.json");
            Mod.Logger.Debug("Saved karma colors configuration");
        }
        catch (Exception ex)
        {
            Mod.Logger.Error("Failed saving karma colors config: " + ex.Message);
        }
    }

    private bool IsValidHexColor(string color)
    {
        if (string.IsNullOrEmpty(color)) return false;
        if (color.Length == 6) color = "#" + color;
        if (color.Length != 7 || color[0] != '#') return false;
        
        for (int i = 1; i < color.Length; i++)
        {
            char c = color[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private TextCommandResult OnColorKarmaCommand(TextCommandCallingArgs args)
    {
        string levelName = args[0] as string;
        string colorCode = args[1] as string;

        if (string.IsNullOrEmpty(levelName) || string.IsNullOrEmpty(colorCode))
            return TextCommandResult.Error("Уровень кармы и код цвета не могут быть пустыми");

        if (!Enum.TryParse<EnumKarmaLevel>(levelName, true, out var karmaLevel))
            return TextCommandResult.Error("Неверный уровень кармы. Используйте: Divine, White, Blue, Green, Yellow, Red, Black");

        if (!IsValidHexColor(colorCode))
            return TextCommandResult.Error("Неверный цвет. Используйте шестнадцатеричный код цвета (например, '#A7FFEB' или 'A7FFEB')");

        if (colorCode.Length == 6) colorCode = "#" + colorCode;

        karmaColors[karmaLevel] = colorCode;
        SaveKarmaConfig();

        string karmaName = karmaNames[karmaLevel];
        return TextCommandResult.Success($"Цвет для {karmaName} изменен на <font color=\"{colorCode}\">{colorCode}</font>");
    }

    private TextCommandResult OnListColorsCommand(TextCommandCallingArgs args)
    {
        string result = "Цвета кармы:\n";
        foreach (var level in Enum.GetValues<EnumKarmaLevel>())
        {
            string karmaName = karmaNames[level];
            string color = karmaColors[level];
            result += $"<font color=\"{color}\">{karmaName}</font> - {color}\n";
        }
        return TextCommandResult.Success(result);
    }

    private TextCommandResult OnResetColorsCommand(TextCommandCallingArgs args)
    {
        foreach (var kvp in defaultKarmaColors)
        {
            karmaColors[kvp.Key] = kvp.Value;
        }
        SaveKarmaConfig();
        return TextCommandResult.Success("Цвета кармы сброшены к значениям по умолчанию");
    }

    public override void Dispose()
    {
        SaveKarmaConfig();
        base.Dispose();
    }
}