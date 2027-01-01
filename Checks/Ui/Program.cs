using IDictionary = System.Collections.IDictionary;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using RetainerCounter;
using Roxyz0501.Dalamud.CommonUi;

internal static unsafe partial class Program
{
    private const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    private static int checks;

    private static void Check(bool test, string description)
    {
        if (!test) throw new InvalidOperationException(description);
        ++checks;
    }

    private static void Main()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "RetainerCounter", "RetainerCounter.csproj"))) root = root.Parent;
        var output = Path.Combine(root!.FullName, "test-output", "ui");
        Directory.CreateDirectory(output);
        var context = ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.IniFilename = null; io.DisplaySize = new(890,650); io.DeltaTime = 1f/60; io.ConfigInputTrickleEventQueue = false;
        var commands = Plugin.CreateCommandReference();
        io.SetClipboardTextFn = (void*)(delegate* unmanaged[Cdecl]<void*, byte*, void>)&CaptureClipboard;
        using var fonts = new LocalizedFonts(DispatchProxy.Create<IFontAtlas, FontProxy>(),
            Loc.Codes.Select(commands.GetFontText).Append(Loc.InfoGlyphs));
        io.Fonts.Build();
        var textures = Renderer.ReadTextures();
        var pins = new List<GCHandle>();
        try
        {
            var labels = (InfoText[])typeof(StandardPluginInfo).GetField("labels", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var sharedText = string.Concat(labels.SelectMany(label => Loc.Codes.Select(label.Get)));
            var chars = (Loc.FontText + Loc.InfoGlyphs + sharedText + string.Concat(Loc.Codes.Select(commands.GetFontText))).Distinct().Where(c => !char.IsControl(c)).ToArray();
            foreach (var face in FontProxy.Faces)
                foreach (var c in chars) Check(face.FindGlyphNoFallback(c) != null, $"Missing glyph U+{(int)c:X4}");
            Check(FontProxy.Faces.Count == 4 && Loc.Codes.Select(LocalizedFonts.Face).SequenceEqual([0,0,0,0,1,2,3]), "Font faces");
            foreach (var (key, row) in Loc.Messages)
            {
                Check(row.Length == 7 && row.All(s => !string.IsNullOrWhiteSpace(s)), key);
                const string placeholder = @"\{\d+(?::[^{}]+)?\}";
                var tokens = Regex.Matches(row[0], placeholder).Select(m=>m.Value).Order().ToArray();
                foreach (var value in row) Check(Regex.Matches(value, placeholder).Select(m=>m.Value).Order().SequenceEqual(tokens), key + " placeholders");
            }

            foreach (var (input, expected) in new (string?,string?)[]
            { ("en-GB","en"),("ja-JP","ja"),("DE_de","de"),("fr","fr"),("ko-KR","ko"),
              ("zh-cn","zh-Hans"),("zh_SG","zh-Hans"),("zh-hk","zh-Hant"),("zh-TW","zh-Hant"),
              ("zh-CN-Hant","zh-Hant"),("zh",null),(null,null),("xx",null) })
                Check(Loc.Normalize(input) == expected, "normalize " + input);
            Check(Loc.Resolve("ko", Dalamud.Game.ClientLanguage.Japanese, "fr") == "ko", "saved language wins");
            Check(Loc.Resolve(null, Dalamud.Game.ClientLanguage.Japanese, "fr") == "ja", "game language first");
            Check(Loc.Resolve(null, null, "zh-HK") == "zh-Hant", "Dalamud language fallback");
            Check(Loc.Resolve(null, null, "zh") == "en", "English final fallback");

            // The window uses its normal drawing code with isolated in-memory fixtures.
            // No game client, IPC provider, network, or character save folder is accessed.
            var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
            void Set(string field, object? value) => typeof(Plugin).GetField(field, Fields)!.SetValue(plugin, value);
            T Get<T>(string field) => (T)typeof(Plugin).GetField(field, Fields)!.GetValue(plugin)!;
            var syntheticDir = Path.Combine(output, "unused-" + Guid.NewGuid().ToString("N"));
            var archive = new InventoryArchive(syntheticDir, (_,_) => {});
            var nq = new Stack(0,0,100,21,false,"1/0");
            var hq = nq with { Slot=1,Hq=true, Quantity=8 };
            var locked = nq with { Slot=2,Fingerprint="protected" };
            archive.Accept(new(1,"Aster Vale","Haven",[nq,hq,locked,nq with { Bag=1 }]));
            archive.Accept(new(2,"Ember Vale","Haven",[nq,hq]));
            var selections = new Dictionary<ulong,HashSet<Stack>>();
            var reader = new InventoryReader(null!,null!,null!,null!);
            var infoType = typeof(InventoryReader).GetNestedType("ItemInfo",BindingFlags.NonPublic)!;
            var cache = (IDictionary)typeof(InventoryReader).GetField("items",Fields)!.GetValue(reader)!;
            cache.Add(100U,Activator.CreateInstance(infoType,"Azure Shard",110U,4U,999U,false,false,true));
            Set("host",RuntimeHelpers.GetUninitializedObject(typeof(SaleHost)));
            Set("prefs",new Store<Preferences>(Path.Combine(syntheticDir,"prefs.json"),_ => true));
            Set("commandsTab", commands);
            Set("commandInfo",new CommandInfo((_,_)=>{}));
            Set("info",new StandardPluginInfo(new PluginDependency("AutoRetainer","AutoRetainer",true,
                new InfoText("AR","AR","AR","AR","AR","AR","AR"))));
            Set("open",true); Set("issue",""); Set("allCharacters",true); Set("reader",reader); Set("archive",archive);
            var batch = new Batch(new UiPlaybackHost());
            Set("batch",batch); Set("fonts",fonts); Set("selections", selections);
            Set("log",Proxy.For<IPluginLog>((m,a) => throw new InvalidOperationException(m.Name,a.OfType<Exception>().FirstOrDefault())));
            Set("pi",Proxy.For<IDalamudPluginInterface>((m,_) => m.Name == "get_InstalledPlugins" ?
                Array.CreateInstance(m.ReturnType.GetGenericArguments().Single(),0) : throw new InvalidOperationException(m.Name)));
            var rgba = new byte[32*32*4];
            for (var i=0; i<32*32; ++i)
            {
                var x=i%32; var y=i/32; bool inside=Math.Abs(x-16)+Math.Abs(y-16)<15;
                rgba[i*4]=inside?(byte)(38+x*2):(byte)22; rgba[i*4+1]=inside?(byte)(142+y*2):(byte)38;
                rgba[i*4+2]=inside?(byte)208:(byte)56; rgba[i*4+3]=255;
            }
            var pin=GCHandle.Alloc(rgba,GCHandleType.Pinned); pins.Add(pin);
            const ulong icon=900;
            textures[icon]=new(pin.AddrOfPinnedObject(),32,32);
            var wrap=Proxy.For<IDalamudTextureWrap>((m,_) => m.Name=="get_Handle" ? new ImTextureID(icon) : throw new InvalidOperationException(m.Name));
            var immediate=Proxy.For<ISharedImmediateTexture>((m,_) => m.Name=="GetWrapOrDefault" ? wrap : throw new InvalidOperationException(m.Name));
            var requested=new HashSet<bool>();
            Set("textures",Proxy.For<ITextureProvider>((m,a) => {
                if (m.Name!="GetFromGameIcon" || a is not [GameIconLookup lookup]) throw new InvalidOperationException(m.Name);
                requested.Add(lookup.ItemHq); return immediate;
            }));
            var draw = typeof(Plugin).GetMethod("Draw",Fields)!.CreateDelegate<Action>(plugin);
            void Frame()
            {
                ImGui.NewFrame(); ImGui.SetNextWindowPos(Vector2.Zero);
                ImGui.SetWindowSize("Retainer Counter###RetainerCounter", io.DisplaySize);
                draw(); ImGui.Render();
                Check(Get<int>("drawFailures")==0 && ImGui.GetDrawData().TotalVtxCount>200,"Window draw");
            }
            void Click(Vector2 p)
            {
                io.AddMousePosEvent(p.X,p.Y); Frame();
                io.AddMouseButtonEvent(0,true); Frame();
                io.AddMouseButtonEvent(0,false); Frame(); Frame();
            }
            void Save(string name) => Renderer.Snapshot(Path.Combine(output,name+".png"),textures);
            Vector2 Label(string key, float minX = 0) => LabelPoint(Loc.Get(Get<string>("language"), key), Get<string>("language"), minX);
            void Press(string key) => Click(Label(key));
            (Vector2 Start, Vector2 Pause, Vector2 Stop) Toolbar(string playKey = "Start", string pauseKey = "Pause")
            {
                var play = Label(playKey);
                var pause = Label(pauseKey, play.X + 1);
                // In Japanese, the word for stop can also be the suffix of pause.
                var stop = Label("Stop", pause.X + ImGui.CalcTextSize("xx").X + 28);
                var tabBottom = FindTabs(6).BarRect.Max.Y;
                Check(play.Y > tabBottom && play.Y < tabBottom + 38 &&
                      Math.Abs(play.Y - pause.Y) <= 8 && Math.Abs(play.Y - stop.Y) <= 8 && stop.X > pause.X,
                    "play, pause/resume and stop share the first row under Inventory");
                return (play, pause, stop);
            }
            ImGuiTabBarPtr FindTabs(int count)
            {
                var state=ImGui.GetCurrentContext();
                for(int i=0;i<state.TabBars.Buf.Size;i++)
                {
                    ImGuiTabBarPtr bar = &state.TabBars.Buf.Data[i];
                    if(bar.Tabs.Size==count && bar.CurrFrameVisible==state.FrameCount) return bar;
                }
                throw new InvalidOperationException($"No {count}-tab bar");
            }
            Vector2 Center(ImGuiTabBarPtr bar,int i) => new(bar.BarRect.Min.X+bar.Tabs[i].Offset+bar.Tabs[i].Width/2,
                (bar.BarRect.Min.Y+bar.BarRect.Max.Y)/2);
            string TabName(ImGuiTabBarPtr bar,int i) =>
                Marshal.PtrToStringUTF8((nint)(bar.TabsNames.Buf.Data+bar.Tabs[i].NameOffset))!;
            foreach(var code in Loc.Codes)
            {
                Set("language",code);
                for(int i=0;i<4;i++) Frame();
                var top=FindTabs(6);
                var tabs=Enumerable.Range(0,6).Select(i => TabName(top,i).Split("###")[^1]).ToArray();
                Check(tabs.SequenceEqual(["Inventory","Settings","PluginCommandReference","DependencyInfo","LanguageSettings","Support"]),code+" tab order");
                Check(FindTabs(4).WidthAllTabs <= 280,code+" bag tabs");
                Toolbar();
                Save(code+"-inventory");
                for(int i=1;i<6;i++) {
                    Click(Center(FindTabs(6),i));
                    Check(FindTabs(6).VisibleTabId==FindTabs(6).Tabs[i].ID,code+" open tab "+i);
                    if (i == 2)
                    {
                        Check(TabName(FindTabs(6),i) == StandardPluginCommands.Title(code) + "###PluginCommandReference",
                            code + " command title");
                        CheckCommandRows(code, draw, Frame, Click);
                        Check(Get<bool>("open") && Get<Line[]?>("submitted") == null && !Get<Batch>("batch").Active,
                            "copy has no effect on the command handler or sale queue");
                    }
                }
                Click(Center(FindTabs(6),0));
            }
            Set("language","ja"); for(int i=0;i<4;i++) Frame();
            Set("archive", new InventoryArchive(syntheticDir, (_,_) => {}));
            Frame(); Frame();
            var emptyBar = Toolbar();
            Check(emptyBar.Start.Y < Label("NoBags").Y, "controls before empty-inventory guidance");
            Click(emptyBar.Start); Click(emptyBar.Pause); Click(emptyBar.Stop);
            Check(!batch.Active && Get<Line[]?>("review") == null && Get<Line[]?>("submitted") == null,
                "empty toolbar cannot start, pause or submit");
            Set("archive", archive);
            Frame(); Frame();
            io.DisplaySize = new(700, 300);
            Frame(); Frame();
            var beforeScroll = Toolbar();
            io.AddMousePosEvent(200, 240);
            Frame(); Frame();
            var scrollBody = ImGui.GetCurrentContext().HoveredWindow;
            Check(!scrollBody.IsNull && scrollBody.ScrollMax.Y > 0, "inventory body can scroll");
            io.AddMouseWheelEvent(0, -4);
            Frame(); Frame();
            Check(scrollBody.Scroll.Y > 0 && Toolbar() == beforeScroll, "scrolling inventory keeps playback controls fixed");
            io.AddMouseWheelEvent(0, 20);
            Frame(); Frame();
            io.DisplaySize = new(890, 650);
            Frame(); Frame();
            Check(requested.SetEquals([false,true]),"NQ/HQ textures");
            var bags=FindTabs(4);
            var first=new Vector2(bags.BarRect.Min.X+22,bags.BarRect.Max.Y+27);
            Click(first); Check(selections[1].SetEquals([nq]),"NQ stack selected");
            Click(first + new Vector2(96,0)); Check(selections[1].SetEquals([nq]),"Protected slot disabled");
            Click(first + new Vector2(48,0)); Check(selections[1].SetEquals([nq,hq]),"HQ stack selected independently");
            Click(first + new Vector2(48,0)); Check(selections[1].SetEquals([nq]),"HQ deselected independently");
            // Actual Japanese window controls, with the default 890 × 650 layout.
            Press("AddTargets");
            Check(selections[1].SetEquals([nq,nq with {Bag=1}]) && selections[2].SetEquals([nq]), "matching NQ on both characters");
            Press("Both");
            Check(Get<bool>("bothQualities"), "include both qualities checkbox");
            Press("AllChars");
            Check(!Get<bool>("allCharacters"), "this character only checkbox");
            Press("AddTargets");
            Check(selections[1].SetEquals([nq,hq,nq with {Bag=1}]) && selections[2].SetEquals([nq]), "both qualities, current character only");
            Press("AllChars"); Press("AddTargets");
            Check(selections[2].SetEquals([nq,hq]), "both qualities, all characters");
            io.AddMousePosEvent(880,635); Frame(); Frame(); Save("ja-selected");
            Click(Center(FindTabs(4),1));
            Check(FindTabs(4).VisibleTabId==FindTabs(4).Tabs[1].ID, "second bag tab");
            Click(Center(FindTabs(4),0));
            Click(Toolbar().Start);
            var plan = Get<Line[]>("review");
            Check(plan.Length==5 && plan.Count(l=>l.Item.Hq)==2 && plan.All(l=>l.Item.Fingerprint!="protected"), "review contents");
            Frame(); Frame(); Save("ja-review");
            var reviewBar = Toolbar("SellBatch");
            Check(reviewBar.Start.Y < Label("Review").Y && Get<Line[]?>("submitted") == null, "review before any submission");
            Click(reviewBar.Start);
            Check(Get<Line[]?>("submitted") == null && Get<Line[]?>("review") == plan, "rapid second click cannot approve");
            Press("Remove");
            Check(Get<Line[]>("review").Length==4 && !selections[1].Contains(nq), "remove one reviewed stack");
            Press("Back");
            Check(Get<Line[]?>("review")==null && selections.Values.Sum(s=>s.Count)==4, "return to the selection");
            Click(Toolbar().Start);
            Click(Toolbar("SellBatch").Stop);
            Check(Get<Line[]?>("review") == null && Get<Line[]?>("submitted") == null && selections.Values.Sum(s => s.Count) == 4,
                "stop during review preserves the selection");
            void Approve()
            {
                Click(Toolbar().Start);
                int wait = (int)Math.Ceiling(io.MouseDoubleClickTime / io.DeltaTime) + 1;
                for (int i = 0; i < wait; i++) Frame();
                Click(Toolbar("SellBatch").Start);
                Check(Get<Line[]?>("review") == null && Get<Line[]>("submitted").Length == 4, "explicit toolbar approval queues four reviewed stacks");
            }
            Approve();
            var pending = Toolbar();
            Check(pending.Start.Y < Label("Starting").Y, "toolbar precedes submitted status");
            var countText = string.Format(Loc.Get("ja", "Remaining"), 4, 4);
            Check(LabelPoint(countText, "ja").Y > pending.Start.Y, "queued plan shows its own total");
            Click(pending.Stop);
            Check(Get<Line[]?>("submitted") == null && !batch.Active, "stop a queued submission before the framework runs it");
            Approve();
            batch.Start(Get<Line[]>("submitted"), Environment.TickCount64);
            Set("submitted", null);
            Frame(); Frame();
            var active = Toolbar();
            Check(active.Start.Y < Label("Route").Y, "toolbar precedes active progress");
            Click(active.Start);
            Check(batch.Active && Get<Line[]?>("review") == null && Get<Line[]?>("submitted") == null, "start cannot duplicate a running batch");
            Click(active.Pause);
            var held = Toolbar("Start", "Resume");
            Check(batch.Paused && held.Start.Y < Label("Paused").Y, "paused toolbar precedes paused status");
            Check(LabelPoint(countText, "ja").Y > held.Start.Y, "pause preserves the remaining count");
            io.AddMousePosEvent(880,635); Frame(); Frame();
            Save("ja-paused");
            Click(held.Pause);
            Check(batch.Active && !batch.PauseRequested, "resume from the toolbar");
            Click(Toolbar().Pause); Click(Toolbar("Start", "Resume").Stop);
            Check(!batch.Active && !batch.PauseRequested && batch.Message == "Stopped" &&
                  Toolbar().Start.Y < Label("Stopped").Y, "stop while paused and retain controls above results");
            io.DisplaySize=new(700,520);
            foreach(var code in Loc.Codes)
            {
                Set("language",code);
                for(int i=0;i<4;i++) Frame();
                var tab=FindTabs(6);
                Check(tab.WidthAllTabsIdeal<=tab.BarRect.Max.X-tab.BarRect.Min.X,code+" narrow outer tabs");
                var state=ImGui.GetCurrentContext();
                for(int i=0;i<state.Tables.Buf.Size;i++)
                {
                    var table=state.Tables.Buf[i];
                    if(table.LastFrameActive!=state.FrameCount || table.ColumnsCount!=2) continue;
                    for(int j=0;j<2;j++)
                    {
                        var col=table.Columns.Data[j];
                        Check(col.ContentMaxXUnfrozen<=col.MaxX+1,code+" narrow table column "+j);
                    }
                }
            }
            io.DisplaySize=new(890,650); Set("language","ja"); Frame(); Frame();
            Click(Center(FindTabs(6),4));
            foreach(var (code,selfName) in StandardPluginTabs.Languages.Skip(1).Append(StandardPluginTabs.Languages[0]))
            {
                string prior=Get<string>("language");
                Click(new(68,69));
                var popups=ImGui.GetCurrentContext().OpenPopupStack;
                Check(popups.Size==1 && popups[0].Window!=null, "language selector opened");
                var vertices=popups[0].Window->DrawList->VtxBuffer;
                var font=FontProxy.Faces[LocalizedFonts.Face(prior)];
                Vector2? option=null;
                for(int i=0;i+4*selfName.Length<=vertices.Size;i++)
                {
                    int n=0;
                    for(;n<selfName.Length;n++)
                    {
                        var glyph=font.FindGlyphNoFallback(selfName[n]);
                        if(glyph==null || vertices[i+4*n].Uv!=new Vector2(glyph->U0,glyph->V0)) break;
                    }
                    if(n==selfName.Length) { option=(vertices[i].Pos+vertices[i+2].Pos)/2; break; }
                }
                Check(option.HasValue,"visible language choice "+selfName);
                Click(option!.Value);
                Check(Get<string>("language")==code && Get<Store<Preferences>>("prefs").Value.Language==code, "switch and store "+code);
            }
            Set("language","en");
            Frame(); Frame();
            Click(Center(FindTabs(6),2));
            CheckSyntheticCommands(reference => Set("commandsTab", reference), draw, Frame, Click);
            Console.WriteLine($"Passed {checks} checks; {Loc.Messages.Count} strings × 7 languages, {chars.Length} glyphs × 4 faces. Previews: {output}");
        }
        finally
        {
            ImGui.DestroyContext(context);
            foreach(var pin in pins) pin.Free();
            FontProxy.Release();
        }
    }
}

public class Proxy : DispatchProxy
{
    private Func<MethodInfo, object?[], object?> invoke=null!;
    public static T For<T>(Func<MethodInfo,object?[],object?> call) where T:class {
        var result=Create<T,Proxy>(); ((Proxy)(object)result).invoke=call; return result;
    }
    protected override object? Invoke(MethodInfo? m,object?[]? args)=>invoke(m!,args??[]);
}
