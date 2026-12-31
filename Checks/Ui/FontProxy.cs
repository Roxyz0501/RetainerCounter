using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;

// Execute the plugin's actual font callbacks using Dalamud's installed font and a private context.
public unsafe class FontProxy : DispatchProxy
{
    internal static readonly List<ImFontPtr> Faces = [];
    private static readonly List<GCHandle> Pins = [];
    private ImFontPtr face;

    internal static void Release()
    {
        Faces.Clear();
        foreach (var pin in Pins) pin.Free();
        Pins.Clear();
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_BuildStep": return FontAtlasBuildStep.PreBuild;
            case "NewDelegateFontHandle":
                var toolkit = Create<IFontAtlasBuildToolkitPreBuild, FontProxy>();
                ((FontAtlasBuildStepDelegate)args![0]!)(toolkit);
                var handle = Create<IFontHandle, FontProxy>();
                ((FontProxy)(object)handle).face = Faces[^1];
                return handle;
            case "AddDalamudAssetFont":
                if (!Equals(args![0], DalamudAsset.NotoSansCjkRegular))
                    throw new InvalidOperationException("Unexpected font asset.");
                var config = (SafeFontConfig)args[1]!;
                var pin = GCHandle.Alloc(config.GlyphRanges, GCHandleType.Pinned);
                Pins.Add(pin);
                var native = ImGui.ImFontConfig();
                try
                {
                    native.FontDataOwnedByAtlas = true;
                    native.OversampleH = 2;
                    native.OversampleV = 1;
                    native.RasterizerMultiply = 1;
                    native.GlyphMaxAdvanceX = float.MaxValue;
                    native.FontNo = config.FontNo;
                    var asset = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "XIVLauncher/dalamudAssets/dev/UIRes/NotoSansCJK-Regular.ttc");
                    var font = ImGui.GetIO().Fonts.AddFontFromFileTTF(asset, config.SizePx, native, (ushort*)pin.AddrOfPinnedObject());
                    Faces.Add(font);
                    return font;
                }
                finally { native.Destroy(); }
            case "Push": ImGui.PushFont(face); return new PopFont();
            case "Dispose": return null;
            default: throw new NotSupportedException(method.Name);
        }
    }

    private sealed class PopFont : IDisposable
    {
        public void Dispose() => ImGui.PopFont();
    }
}
