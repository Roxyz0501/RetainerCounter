using System.Drawing.Imaging;
using System.Numerics;
using Dalamud.Bindings.ImGui;

// Small CPU renderer for the native ImGui draw lists. The tests need no application window.
internal static unsafe class Renderer
{
    internal readonly record struct Texture(nint Pixels, int Width, int Height);

    // Opposite windings share a single row of pixels at a quad's diagonal.
    private static bool IncludeEdge(Vector2 from, Vector2 to, float det) =>
        (from.Y < to.Y || (from.Y == to.Y && from.X > to.X)) == (det > 0);

    internal static Dictionary<ulong, Texture> ReadTextures()
    {
        var atlas = ImGui.GetIO().Fonts;
        var result = new Dictionary<ulong, Texture>();
        for (int i = 0; i < atlas.Textures.Size; i++)
        {
            byte* pixels;
            int w = 0, h = 0, bytesPerPixel = 0;
            atlas.GetTexDataAsRGBA32(i, &pixels, &w, &h, &bytesPerPixel);
            if (pixels == null || bytesPerPixel != 4) throw new InvalidOperationException("Invalid ImGui atlas.");
            var id = (ulong)i + 1;
            atlas.SetTexID(i, new ImTextureID(id));
            result[id] = new((nint)pixels, w, h);
        }
        return result;
    }

    public static void Snapshot(string path, Dictionary<ulong, Texture> textures)
    {
        var data = ImGui.GetDrawData();
        int width = (int)data.DisplaySize.X, height = (int)data.DisplaySize.Y;
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try
        {
            for (int y = 0; y < height; y++)
                new Span<int>((byte*)bits.Scan0 + y * bits.Stride, width).Fill(0x141c25);
            for (int n = 0; n < data.CmdListsCount; n++)
            {
                var list = new ImDrawListPtr(data.CmdLists[n]);
                for (int c = 0; c < list.CmdBuffer.Size; c++)
                {
                    var cmd = list.CmdBuffer[c];
                    if (cmd.ElemCount == 0) continue;
                    var tex = textures[cmd.TextureId.Handle];
                    var clip = cmd.ClipRect;
                    for (int i = 0; i < cmd.ElemCount; i += 3)
                    {
                        int v = (int)cmd.VtxOffset, j = (int)cmd.IdxOffset + i;
                        var a = list.VtxBuffer[v + list.IdxBuffer[j]];
                        var b = list.VtxBuffer[v + list.IdxBuffer[j + 1]];
                        var d = list.VtxBuffer[v + list.IdxBuffer[j + 2]];
                        int x0 = Math.Max(0, (int)Math.Max(clip.X, Math.Min(a.Pos.X, Math.Min(b.Pos.X, d.Pos.X))));
                        int x1 = Math.Min(width, (int)Math.Min(clip.Z, MathF.Ceiling(Math.Max(a.Pos.X, Math.Max(b.Pos.X, d.Pos.X)))));
                        int y0 = Math.Max(0, (int)Math.Max(clip.Y, Math.Min(a.Pos.Y, Math.Min(b.Pos.Y, d.Pos.Y))));
                        int y1 = Math.Min(height, (int)Math.Min(clip.W, MathF.Ceiling(Math.Max(a.Pos.Y, Math.Max(b.Pos.Y, d.Pos.Y)))));
                        float det = (b.Pos.Y - d.Pos.Y) * (a.Pos.X - d.Pos.X) + (d.Pos.X - b.Pos.X) * (a.Pos.Y - d.Pos.Y);
                        if (Math.Abs(det) < 0.001f) continue;
                        bool edgeU = IncludeEdge(b.Pos, d.Pos, det);
                        bool edgeT = IncludeEdge(d.Pos, a.Pos, det);
                        bool edgeS = IncludeEdge(a.Pos, b.Pos, det);
                        for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            float dx = x + 0.5f - d.Pos.X, dy = y + 0.5f - d.Pos.Y;
                            float u = ((b.Pos.Y - d.Pos.Y) * dx + (d.Pos.X - b.Pos.X) * dy) / det;
                            float t = ((d.Pos.Y - a.Pos.Y) * dx + (a.Pos.X - d.Pos.X) * dy) / det;
                            float s = ((a.Pos.Y - b.Pos.Y) * (x + .5f - b.Pos.X) +
                                       (b.Pos.X - a.Pos.X) * (y + .5f - b.Pos.Y)) / det;
                            if (u < 0 || t < 0 || s < 0 || (u == 0 && !edgeU) ||
                                (t == 0 && !edgeT) || (s == 0 && !edgeS)) continue;
                            var uv = a.Uv * u + b.Uv * t + d.Uv * s;
                            int tx = Math.Clamp((int)(uv.X * tex.Width), 0, tex.Width - 1);
                            int ty = Math.Clamp((int)(uv.Y * tex.Height), 0, tex.Height - 1);
                            byte* sample = (byte*)tex.Pixels + (ty * tex.Width + tx) * 4;
                            byte* pixel = (byte*)bits.Scan0 + y * bits.Stride + x * 4;
                            float alpha = ((a.Col >> 24) * u + (b.Col >> 24) * t + (d.Col >> 24) * s) * sample[3] / 65025f;
                            for (int k = 0; k < 3; k++)
                            {
                                int shift = k * 8;
                                float color = (((a.Col >> shift) & 255) * u + ((b.Col >> shift) & 255) * t +
                                               ((d.Col >> shift) & 255) * s) * sample[k] / 255f;
                                pixel[2 - k] = (byte)Math.Clamp(color * alpha + pixel[2 - k] * (1 - alpha), 0, 255);
                            }
                        }
                    }
                }
            }
        }
        finally { bitmap.UnlockBits(bits); }
        bitmap.Save(path, ImageFormat.Png);
    }
}
