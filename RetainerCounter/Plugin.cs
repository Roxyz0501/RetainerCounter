using Dalamud.Game.Command;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Roxyz0501.Dalamud.CommonUi;

namespace RetainerCounter;

public sealed partial class Plugin : IDalamudPlugin
{
    private const string Command = "/retainercounter";
    private const string StopCommand = "stop";
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IGameInventory inventory;
    private readonly ITextureProvider textures;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly CommandInfo commandInfo;
    private readonly Store<Preferences> prefs;
    private readonly InventoryArchive archive;
    private readonly InventoryReader reader;
    private readonly SaleHost host;
    private readonly RetainerBridge bridge;
    private readonly Batch batch;
    private readonly LocalizedFonts fonts;
    private readonly StandardPluginInfo info;
    private readonly StandardPluginCommands commandsTab = CreateCommandReference();
    private readonly object gate = new();
    private readonly CancellationTokenRegistration shutdown, unloading;
    private readonly Dictionary<ulong, HashSet<Stack>> selections = [];
    private bool open, dirty = true, stopping, disposed, notify, bothQualities, allCharacters = true;
    private long nextCapture, nextRun, nextFlush;
    private int captureFailures, drawFailures;
    private string language, issue = "";
    private ulong selectedCid;
    private Line[]? review, submitted;
    private int? added;
    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IClientState client, IPlayerState player, IObjectTable objects, IGameInventory inventory,
        IDataManager data, ITextureProvider textures, IGameGui gui, ITargetManager targets, ICondition conditions,
        ISeStringEvaluator evaluator, IKeyState keys, IGameLifecycle lifetime, IChatGui chat, IPluginLog log)
    {
        this.pi = pi; this.commands = commands; this.framework = framework; this.client = client;
        this.inventory = inventory; this.textures = textures; this.chat = chat; this.log = log;
        reader = new(player, objects, inventory, data);
        bridge = new(pi, commands);
        var desk = new RetainerDesk(gui, objects, targets, conditions, player, data, evaluator, keys);
        var folder = pi.GetPluginConfigDirectory();
        host = new(client, player, conditions, bridge, desk, reader, Path.Combine(folder, "sales-utc"));
        batch = new(host);
        void Report(string key, Exception? ex) { issue = key; log.Warning("Retainer Counter storage {Key} {Error}", key, ex?.GetType().Name ?? ""); }
        prefs = new(pi.ConfigFile.FullName, p => p.Language == null || p.Language.Length <= 64, Report);
        archive = new(Path.Combine(folder, "bags"), Report);
        language = Loc.Normalize(prefs.Value.Language) ?? InitialLanguage();
        if (language != prefs.Value.Language) prefs.Edit(p => p.Language = language);
        fonts = new(pi.UiBuilder.FontAtlas, Loc.Codes.Select(commandsTab.GetFontText).Append(Loc.InfoGlyphs));
        info = new(new PluginDependency("AutoRetainer", "AutoRetainer", true, LocalizedText("ArPurpose")),
            new PluginDependency("Lifestream", "Lifestream", false, LocalizedText("LsPurpose")));
        commandInfo = new(OnCommand) { HelpMessage = T("Command") };
        if (!commands.AddHandler(Command, commandInfo))
        {
            fonts.Dispose(); archive.Dispose(); prefs.Dispose();
            throw new InvalidOperationException("Retainer Counter command already registered.");
        }
        nextFlush = Environment.TickCount64 + 60_000;
        framework.Update += Update;
        inventory.InventoryChangedRaw += InventoryChanged;
        client.Login += Login;
        client.Logout += Logout;
        pi.UiBuilder.Draw += DrawWindow;
        pi.UiBuilder.OpenConfigUi += Open;
        pi.UiBuilder.OpenMainUi += Open;
        shutdown = lifetime.GameShuttingDownToken.Register(Shutdown);
        unloading = lifetime.DalamudUnloadingToken.Register(Shutdown);
    }

    private string InitialLanguage()
    {
        Dalamud.Game.ClientLanguage? game;
        string? ui;
        try { game = client.ClientLanguage; } catch { game = null; }
        try { ui = pi.UiLanguage; } catch { ui = null; }
        return Loc.Resolve(null, game, ui);
    }

    internal static StandardPluginCommands CreateCommandReference() => new(
        new PluginCommand(Command, LocalizedText("CommandToggle")),
        new PluginCommand(Command, LocalizedText("CommandStop"), [StopCommand]));

    private static InfoText LocalizedText(string key)
    {
        string L(string code) => Loc.Get(code, key);
        return new(L("en"), L("ja"), L("de"), L("fr"), L("ko"), L("zh-Hans"), L("zh-Hant"));
    }
    private string T(string key) => Loc.Get(language, key);
    private void DrawWindow()
    {
        if (!open || stopping) return;
        // A toolbar click and a framework sale step must see the same batch state.
        lock (gate) Draw();
    }

    private void Open() { open = true; drawFailures = 0; MarkDirty(); }
    private void OnCommand(string _, string args)
    {
        lock (gate)
        {
            if (stopping) return;
            if (args.Trim().Equals(StopCommand, StringComparison.OrdinalIgnoreCase)) Cancel();
            else if (!open) Open(); else open = false;
        }
    }
    private void Cancel()
    {
        review = submitted = null;
        if (batch.Active) { batch.Stop(); notify = true; }
    }
    private void MarkDirty() { dirty = true; captureFailures = 0; }
    private void Login() { MarkDirty(); nextCapture = Environment.TickCount64 + 1200; }
    private void InventoryChanged(IReadOnlyCollection<InventoryEventArgs> events)
    {
        foreach (var change in events)
            if ((uint)change.Item.ContainerType < 4) { MarkDirty(); break; }
    }
    private void Logout(int _, int __)
    {
        lock (gate)
        {
            if (stopping) return;
            if (batch.Active) { batch.Logout(); notify |= !batch.Active; }
            review = submitted = null;
            archive.Flush(); prefs.Flush(); MarkDirty();
        }
    }
    private void Update(IFramework _)
    {
        lock (gate)
        {
            if (stopping) return;
            var now = Environment.TickCount64;
            if (now >= nextFlush)
            {
                nextFlush = now + 60_000;
                prefs.Flush(); archive.Flush();
            }
            if (now >= nextCapture && dirty && captureFailures < 3 && client.IsLoggedIn)
            {
                nextCapture = now + 1000;
                try
                {
                    if (reader.Capture() is { } snapshot)
                    {
                        archive.Accept(snapshot);
                        if (selectedCid == 0) selectedCid = snapshot.Cid;
                        if (issue == "CaptureFailed") issue = "";
                        dirty = false;
                    }
                    else { nextCapture = now + 3000; ++captureFailures; }
                }
                catch (Exception ex)
                {
                    if (++captureFailures == 1) log.Warning(ex, "Could not capture inventory.");
                }
                if (captureFailures >= 3) issue = "CaptureFailed";
            }
            if (submitted == null && !batch.Active && !notify && (!host.PendingClose || host.ReleaseFailed)) return;
            if (now < nextRun) return;
            nextRun = now + (host.PendingClose ? 1000 : 320);
            try
            {
                host.TryRelease();
                if (submitted is { } plan)
                {
                    submitted = null;
                    if (!host.Ready) { issue = "ArBusy"; return; }
                    var others = plan.Where(l => l.Cid != host.Cid).Select(l => (l.Cid, l.Name, l.World)).Distinct().ToArray();
                    if (others.Length > 0 && (!bridge.CanSwitch || !bridge.KnownAll(others)))
                    { issue = "TravelFailed"; return; }
                    selections.Clear();
                    issue = "";
                    batch.Start(plan, now);
                }
                if (batch.Active)
                {
                    batch.Tick(now);
                    notify |= !batch.Active;
                }
            }
            catch (Exception ex)
            {
                log.Warning(ex, "Sale queue interrupted");
                batch.Stop("OperationFailed"); issue = "OperationFailed"; notify = true;
            }
            if (notify)
            {
                notify = false;
                MarkDirty();
                if (prefs.Value.Notify) chat.Print($"{T(batch.Message)}   {T("Sold")} {batch.Confirmed}/{batch.Total}", "Retainer Counter");
            }
        }
    }

    private void Shutdown()
    {
        lock (gate)
        {
            if (stopping) return;
            stopping = true;
            framework.Update -= Update; client.Logout -= Logout; client.Login -= Login;
            inventory.InventoryChangedRaw -= InventoryChanged;
            pi.UiBuilder.Draw -= DrawWindow; pi.UiBuilder.OpenConfigUi -= Open; pi.UiBuilder.OpenMainUi -= Open;
            commands.RemoveHandler(Command);
            try { bridge.Dispose(); }
            finally { archive.Dispose(); prefs.Dispose(); }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        shutdown.Dispose(); unloading.Dispose(); Shutdown(); fonts.Dispose();
        disposed = true;
    }
}
