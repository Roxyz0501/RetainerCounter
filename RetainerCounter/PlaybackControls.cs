using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace RetainerCounter;

public sealed partial class Plugin
{
    private enum PlaybackIcon { Play, Pause, Stop }
    private double confirmEnabledAt;
    private string? progressHint;

    private void DrawPlaybackControls()
    {
        progressHint = null;
        bool confirming = review != null;
        bool running = batch.Active || submitted != null;
        bool canPlay = !running && !host.PendingClose && (confirming
            ? review!.Length > 0 && ImGui.GetTime() >= confirmEnabledAt
            : HasSelection());
        if (PlaybackButton(PlaybackIcon.Play, confirming ? "SellBatch" : "Start",
                confirming ? "###PlaybackConfirm" : "###PlaybackStart", canPlay, first: true))
        {
            if (review is { } plan)
            {
                submitted = plan;
                review = null;
            }
            else
            {
                review = BuildPlan();
                added = null;
                // The confirmation occupies the same position. Consume a double-click as one review request.
                confirmEnabledAt = ImGui.GetTime() + ImGui.GetIO().MouseDoubleClickTime;
            }
        }
        PlaybackHint(confirming ? "ConfirmSaleHint" : "StartHint");

        bool resume = batch.PauseRequested;
        if (PlaybackButton(resume ? PlaybackIcon.Play : PlaybackIcon.Pause,
                resume ? "Resume" : "Pause", "###PlaybackPause", batch.Active))
        {
            var now = Environment.TickCount64;
            if (resume) batch.Resume(now);
            else batch.Pause(now);
        }
        PlaybackHint(resume ? "ResumeHint" : "PauseHint");

        if (PlaybackButton(PlaybackIcon.Stop, "Stop", "###PlaybackStop", running || confirming))
            Cancel();
        PlaybackHint(confirming ? "Back" : "StopHint");
    }

    private bool HasSelection()
    {
        foreach (var marked in selections.Values)
            if (marked.Count > 0) return true;
        return false;
    }

    private void PlaybackHint(string key)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)
            && !ImGui.IsItemFocused()) return;
        if (batch.Active || submitted != null)
        {
            progressHint = key;
            return;
        }
        ImGui.BeginTooltip();
        try
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetFontSize() * 22);
            try { ImGui.TextUnformatted(T(key)); }
            finally { ImGui.PopTextWrapPos(); }
        }
        finally { ImGui.EndTooltip(); }
    }

    private bool PlaybackButton(PlaybackIcon icon, string labelKey, string id, bool enabled, bool first = false)
    {
        var label = T(labelKey);
        float em = ImGui.GetTextLineHeight();
        float padding = ImGui.GetStyle().FramePadding.X;
        float width = ImGui.CalcTextSize(label).X + padding * 2 + em * 1.25f;
        if (!first)
        {
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < width) ImGui.NewLine();
        }
        ImGui.BeginDisabled(!enabled);
        ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(1, .5f));
        try
        {
            bool clicked = ImGui.Button(label + id, new(width, ImGui.GetFrameHeight() + em * .28f));
            var min = ImGui.GetItemRectMin();
            var center = new Vector2(min.X + padding + em * .43f, (min.Y + ImGui.GetItemRectMax().Y) * .5f);
            float radius = em * .31f;
            var draw = ImGui.GetWindowDrawList();
            uint color = ImGui.GetColorU32(ImGuiCol.Text);
            switch (icon)
            {
                case PlaybackIcon.Play:
                    draw.AddTriangleFilled(center + new Vector2(-radius, -radius),
                        center + new Vector2(radius, 0), center + new Vector2(-radius, radius), color);
                    break;
                case PlaybackIcon.Pause:
                    draw.AddRectFilled(center - new Vector2(radius), center + new Vector2(-radius * .25f, radius), color);
                    draw.AddRectFilled(center + new Vector2(radius * .25f, -radius), center + new Vector2(radius), color);
                    break;
                case PlaybackIcon.Stop:
                    draw.AddRectFilled(center - new Vector2(radius), center + new Vector2(radius), color);
                    break;
            }
            return clicked;
        }
        finally
        {
            ImGui.PopStyleVar();
            ImGui.EndDisabled();
        }
    }
}
