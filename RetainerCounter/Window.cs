using System.Numerics;
using Dalamud.Bindings.ImGui;
using Roxyz0501.Dalamud.CommonUi;

namespace RetainerCounter;

public sealed partial class Plugin
{
    private ImFontPtr gameFont;
    private static readonly Vector4 Accent = new(.56f, .86f, .78f, 1);
    private void Draw()
    {
        if (stopping || !open) return;
        try
        {
            gameFont = ImGui.GetFont();
            using var font = fonts.Push(language);
            ImGui.SetNextWindowSize(new(890, 650), ImGuiCond.FirstUseEver);
            var show = ImGui.Begin("Retainer Counter###RetainerCounter", ref open);
            try
            {
                if (show && ImGui.BeginTabBar("###CounterTabs"))
                {
                    try
                    {
                        if (ImGui.BeginTabItem(T("Inventory") + "###Inventory"))
                        {
                            try { DrawInventory(); } finally { ImGui.EndTabItem(); }
                        }
                        StandardPluginTabs.DrawStandardTrailingTabs(T("Settings"), "Settings", Settings,
                            T("Language"), Language, T("Support"), Support, StandardPluginInfo.Title(language),
                            () => info.Draw(pi, language),
                            commandsLabel: StandardPluginCommands.Title(language),
                            drawCommands: () => commandsTab.Draw(language));
                    }
                    finally { ImGui.EndTabBar(); }
                }
            }
            finally { ImGui.End(); }
            drawFailures = 0;
        }
        catch (Exception ex)
        {
            if (++drawFailures == 1) log.Warning(ex, "Inventory window could not be rendered");
            if (drawFailures >= 3) { open = false; Cancel(); chat.Print(T("DrawError"), "Retainer Counter"); }
        }
    }

    private void DrawInventory()
    {
        DrawPlaybackControls();
        if (batch.Active || submitted != null) DrawSaleProgress();
        ImGui.Separator();
        var body = review != null ? "###ReviewBody" :
            batch.Active || submitted != null ? "###SaleBody" : "###InventoryBody";
        var visible = ImGui.BeginChild(body, Vector2.Zero);
        try { if (visible) DrawInventoryBody(); }
        finally { ImGui.EndChild(); }
    }

    private void DrawSaleProgress()
    {
        int total = submitted?.Length ?? batch.Total;
        int remaining = submitted?.Length ?? batch.Remaining;
        var status = batch.Paused ? "Paused" : batch.PauseRequested ? "Pausing" :
            batch.Active ? batch.Phase.ToString() : "Starting";
        ImGui.PushTextWrapPos(0);
        try
        {
            ImGui.TextColored(Accent, $"{T(status)}    {string.Format(T("Remaining"), remaining, total)}");
            if (batch.DisplayLine is { } line)
            {
                var owner = $"{line.Name}@{line.World}";
                GameText(batch.Phase == Stage.Closing ? owner :
                    $"{owner}    {reader.Name(line.Item)} {(line.Item.Hq ? "HQ" : "NQ")} ×{line.Item.Quantity:N0}");
            }
        }
        finally { ImGui.PopTextWrapPos(); }
        int completed = total - remaining;
        ImGui.ProgressBar((float)completed / Math.Max(1, total), new(-1, 21), $"{completed} / {total}");
    }

    private void DrawInventoryBody()
    {
        if (issue.Length != 0) ImGui.TextWrapped(T(issue));
        if (host.ReleaseFailed)
        {
            ImGui.TextWrapped(T("ReleaseFailed"));
            if (ImGui.Button(T("Retry") + "###Release")) host.RetryRelease();
        }
        else if (host.PendingClose) ImGui.TextWrapped(T("CloseManually"));
        if (batch.Active || submitted != null)
        {
            ImGui.TextWrapped(T("CancelHint"));
            if (progressHint != null) ImGui.TextWrapped(T(progressHint));
            return;
        }
        if (review is { } plan) { DrawReview(plan); return; }
        if (batch.Message.Length != 0)
        {
            ImGui.TextWrapped($"{T(batch.Message)}   {T("Sold")} {batch.Confirmed}   {T("Changed")} {batch.Skipped}");
            if (batch.Results.Count > 0 && ImGui.TreeNode(T("Results") + "###Results"))
            {
                try
                {
                    foreach (var (item, status) in batch.Results)
                    {
                        ImGui.TextUnformatted(T(status)); ImGui.SameLine();
                        GameText($"{item.Name}@{item.World}   {reader.Name(item.Item)} ×{item.Item.Quantity:N0}");
                    }
                }
                finally { ImGui.TreePop(); }
            }
        }
        var current = archive.Get(selectedCid);
        if (current?.Inventory == null) current = archive.Characters.FirstOrDefault();
        if (current?.Inventory is not { } character)
        {
            ImGui.TextWrapped(T("NoBags"));
            if (ImGui.Button(T("Refresh"))) MarkDirty();
            return;
        }
        selectedCid = character.Cid;
        ImGui.SetNextItemWidth(Math.Min(320, ImGui.GetContentRegionAvail().X * .65f));
        ImGui.PushFont(gameFont);
        try
        {
            if (ImGui.BeginCombo("###Character", $"{character.Name}@{character.World}"))
            {
                try
                {
                    foreach (var entry in archive.Characters.OrderBy(c => c.Inventory!.Name))
                    {
                        var c = entry.Inventory!;
                        if (ImGui.Selectable($"{c.Name}@{c.World}###{c.Cid}", c.Cid == selectedCid))
                        { selectedCid = c.Cid; character = c; current = entry; added = null; }
                    }
                }
                finally { ImGui.EndCombo(); }
            }
        }
        finally { ImGui.PopFont(); }
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Refresh") + "###Refresh")) { MarkDirty(); issue = ""; }
        ImGui.TextDisabled($"{T("BagDate")}   {current.ChangedAt.LocalDateTime:g}");
        if (!selections.TryGetValue(selectedCid, out var marked)) selections[selectedCid] = marked = [];
        if (ImGui.BeginTable("###BagsAndSelection", 2, ImGuiTableFlags.Resizable))
        {
            try
            {
                ImGui.TableSetupColumn("###Grid", ImGuiTableColumnFlags.WidthFixed, ImGui.GetTextLineHeight() * 15.5f);
                ImGui.TableSetupColumn("###Matching", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableNextRow(); ImGui.TableNextColumn();
                InventoryGrid.Draw(character, reader, textures, marked, false, T, gameFont);
                ImGui.TableNextColumn();
                ImGui.TextColored(Accent, T("AddMatching"));
                ImGui.TextWrapped(T("MatchHint"));
                ImGui.Checkbox(T("Both") + "###Both", ref bothQualities);
                ImGui.Checkbox(T("AllChars") + "###AllChars", ref allCharacters);
                ImGui.BeginDisabled(marked.Count == 0);
                try
                {
                    if (ImGui.Button(T("AddTargets") + "###Apply"))
                        added = Selection.AddMatching(character.Cid, marked, archive.Characters, selections,
                            reader.Sellable, allCharacters, bothQualities);
                }
                finally { ImGui.EndDisabled(); }
                if (added.HasValue) ImGui.TextWrapped(string.Format(T("Added"), added.Value));
                ImGui.Separator();
                int count = 0;
                foreach (var (cid, matches) in selections)
                {
                    if (matches.Count == 0 || archive.Get(cid)?.Inventory is not { } owner) continue;
                    count += matches.Count;
                    GameText($"{owner.Name}@{owner.World}   ×{matches.Count}");
                }
                if (count > 0)
                {
                    ImGui.TextUnformatted(string.Format(T("StackCount"), count));
                    if (ImGui.SmallButton(T("Clear") + "###Clear")) { selections.Clear(); added = null; }
                }
            }
            finally { ImGui.EndTable(); }
        }
    }

    private Line[] BuildPlan() => selections.SelectMany(pair => archive.Get(pair.Key)?.Inventory is { } c
        ? pair.Value.OrderBy(s => s.Bag).ThenBy(s => s.Slot)
            .Select(s => new Line(c.Cid, c.Name, c.World, s, reader.UnitPrice(s)))
        : Enumerable.Empty<Line>()).ToArray();

    private void DrawReview(Line[] plan)
    {
        ImGui.TextColored(Accent, T("Review"));
        ImGui.TextWrapped(T("ReviewHint"));
        ImGui.TextWrapped(T("Buyback"));
        ImGui.TextUnformatted($"{string.Format(T("StackCount"), plan.Length)}    {T("Estimate")}   {plan.Sum(l => (long)l.Item.Quantity * l.Price):N0} gil");
        if (ImGui.Button(T("Back") + "###Back")) { review = null; return; }
        if (!ImGui.BeginTable("###ReviewList", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY, new(0, Math.Max(150, ImGui.GetContentRegionAvail().Y - 4)))) return;
        try
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn(T("Character"));
            ImGui.TableSetupColumn(T("Item"));
            ImGui.TableSetupColumn(T("Estimate"), ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("###Remove", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();
            int i = 0;
            foreach (var l in plan)
            {
                ImGui.TableNextRow(); ImGui.TableNextColumn(); GameText($"{l.Name}@{l.World}");
                ImGui.TableNextColumn(); GameText($"{reader.Name(l.Item)}{(l.Item.Hq ? " HQ" : " NQ")} ×{l.Item.Quantity:N0}  [{l.Item.Bag+1}/{l.Item.Slot+1}]");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{(long)l.Item.Quantity * l.Price:N0}");
                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"{T("Remove")}###{i++}"))
                {
                    selections[l.Cid].Remove(l.Item);
                    review = BuildPlan();
                    break;
                }
            }
        }
        finally { ImGui.EndTable(); }
    }
    private void GameText(string text)
    {
        ImGui.PushFont(gameFont);
        try { ImGui.TextUnformatted(text); } finally { ImGui.PopFont(); }
    }
    private void Settings()
    {
        var flag = prefs.Value.Notify;
        if (ImGui.Checkbox(T("NotifyOnFinish") + "###Notify", ref flag)) prefs.Edit(p => p.Notify = flag);
        ImGui.TextWrapped(T("Safety"));
        if (issue.StartsWith("Config", StringComparison.Ordinal))
        {
            ImGui.TextWrapped(T(issue));
            if (ImGui.Button(T("Retry"))) { issue = ""; prefs.Retry(); archive.Retry(); }
        }
    }
    private void Language()
    {
        var code = StandardPluginTabs.DrawLanguageSelector(T("Language"), T("LanguageHelp"), language);
        if (code == null) return;
        language = code; prefs.Edit(p => p.Language = code); commandInfo.HelpMessage = T("Command");
    }
    private void Support() => StandardPluginTabs.DrawSupportContent(T("SupportHeading"), T("SupportBody"), T("Recipient"), T("SupportButton"));
}
