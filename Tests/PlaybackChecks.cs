namespace RetainerCounter;

internal static class PlaybackChecks
{
    private static readonly Stack First = new(0, 0, 41, 4, false, "1/0");
    private static readonly Stack Second = First with { Slot = 1, Hq = true };
    private static Line Line(ulong cid, Stack item) => new(cid, "Test Character", "Home", item, 10);

    public static void Run(Action<bool, string> check)
    {
        foreach (var phase in new[] { Stage.Route, Stage.Opening, Stage.Check, Stage.Selling })
        {
            var desk = new Desk { WaitingForMenu = true };
            desk.Bags[1] = [First, Second];
            var batch = new Batch(desk);
            batch.Start([Line(1, First), Line(1, Second)], 0);
            int time = 0;
            while (batch.Phase != phase && time < 3) batch.Tick(++time);
            check(batch.Phase == phase, "reached pause point " + phase);
            int calls = desk.SellCalls, starts = desk.Starts, intents = desk.Journal.Count;
            batch.Pause(4);
            batch.Pause(5);
            batch.Tick(300_004);
            check(batch.Active && batch.Paused && batch.PauseRequested && batch.Phase == phase,
                "pause holds queue beyond original phase deadline: " + phase);
            check(desk.SellCalls == calls && desk.Starts == starts && desk.Sales.Count == 0 &&
                desk.Journal.Count == intents && desk.CloseCalls == 0, "no action while paused: " + phase);
            desk.WaitingForMenu = false;
            batch.Resume(300_005);
            batch.Resume(300_006);
            for (int i = 1; i <= 4 && batch.Phase != Stage.Receipt; i++) batch.Tick(300_006 + i);
            check(!batch.Paused && !batch.PauseRequested && batch.Phase == Stage.Receipt &&
                desk.Sales.SequenceEqual([First]) && desk.Journal.Count == 1 && desk.Starts == 1,
                "resumed once at original stack: " + phase);
        }

        {
            var desk = new Desk();
            desk.Bags[1] = [First, Second];
            var batch = new Batch(desk);
            batch.Start([Line(1, First), Line(1, Second)], 0);
            batch.Tick(1); batch.Tick(2); batch.Tick(3);
            var transaction = desk.Journal.Single().Id;
            batch.Pause(4);
            check(batch.PauseRequested && !batch.Paused, "pending receipt may finish");
            batch.Tick(5);
            check(desk.Sales.Count == 1 && desk.Journal.Count == 1, "pending receipt does not resell");
            desk.Gil += 40;
            desk.Bags[1] = [Second];
            batch.Tick(6); batch.Tick(7); batch.Tick(400_000);
            check(batch.Active && batch.Paused && batch.Phase == Stage.Check && batch.Confirmed == 1 &&
                desk.Journal.Count == 2 && desk.Journal.Last().Id == transaction && desk.Sales.Count == 1,
                "confirmed once; next stack held");
            batch.Resume(400_001); batch.Tick(400_002);
            check(desk.Sales.SequenceEqual([First, Second]) && desk.Journal.Count == 3 &&
                desk.Journal.Last().Id != transaction, "resume targets only the next stack");
            batch.Pause(400_003); batch.Resume(400_004); batch.Tick(400_005);
            check(batch.Active && !batch.PauseRequested && batch.Phase == Stage.Receipt && desk.Sales.Count == 2,
                "withdraw pending pause without dispatch");
            batch.Pause(400_006);
            batch.Tick(416_000);
            check(!batch.Active && batch.Message == "Uncertain" && desk.Sales.Count == 2 && desk.Journal.Count == 3,
                "unconfirmed sale retains deadline during pending pause");
        }

        {
            var desk = new Desk();
            desk.Bags[2] = [First];
            var batch = new Batch(desk);
            batch.Start([Line(2, First)], 0);
            batch.Tick(1); batch.Pause(2);
            check(!batch.Paused && batch.PauseRequested && desk.Switches.SequenceEqual([2UL]), "in-flight relog held once");
            batch.Logout(); desk.Cid = 0; batch.Tick(3);
            desk.Cid = 2; batch.Tick(4); batch.Tick(5); batch.Tick(400_000);
            check(batch.Paused && batch.Phase == Stage.Route && desk.Starts == 0 && desk.Switches.Count == 1,
                "pause after arrival before bell access");
            batch.Resume(400_001); batch.Tick(400_002); batch.Tick(400_003); batch.Tick(400_004);
            check(desk.Starts == 1 && desk.Switches.Count == 1 && desk.Sales.SequenceEqual([First]),
                "resume after arrival never issues another switch");
        }

        foreach (bool lastCharacter in new[] { false, true })
        {
            var desk = new Desk();
            desk.Bags[1] = [First];
            var batch = new Batch(desk);
            var current = Line(1, First);
            batch.Start(lastCharacter ? [current] : [current, Line(2, First)], 0);
            batch.Tick(1); batch.Tick(2); batch.Tick(3);
            desk.Bags[1] = []; desk.Gil += 40;
            batch.Tick(4); batch.Pause(5); batch.Tick(6); batch.Tick(7);
            check(desk.CloseCalls == 1 && desk.Releases == 1 && desk.Switches.Count == 0 &&
                batch.Confirmed == 1 && desk.Sales.Count == 1, "finish owned cleanup before pause or completion");
            if (lastCharacter)
                check(!batch.Active && batch.Message == "Finished", "final cleanup completes the batch");
            else
                check(batch.Paused && batch.Phase == Stage.Route, "next character waits after cleanup");
        }

        foreach (var action in new[] { "stop", "timeout", "wrong character" })
        {
            var desk = new Desk();
            desk.Bags[2] = [First];
            var batch = new Batch(desk);
            batch.Start([Line(2, First)], 0);
            batch.Tick(1); batch.Pause(2);
            if (action == "stop") batch.Stop();
            else if (action == "timeout") batch.Tick(180_002);
            else { desk.Cid = 3; batch.Tick(3); }
            desk.Cid = 2;
            batch.Resume(200_000); batch.Tick(200_001);
            check(!batch.Active && desk.Switches.Count == 1 && desk.Starts == 0 && desk.Sales.Count == 0 &&
                batch.Message == (action == "stop" ? "Stopped" : action == "timeout" ? "TravelTimeout" : "ChangedCharacter"),
                "pending relog ends safely on " + action);
        }

        {
            var desk = new Desk();
            desk.Bags[1] = [First];
            var batch = new Batch(desk);
            batch.Start([Line(1, First)], 0);
            batch.Tick(1); batch.Tick(2); batch.Pause(3);
            desk.Bags[1] = [First with { Quantity = 5 }];
            batch.Resume(20_000); batch.Tick(20_001); batch.Tick(20_002);
            check(!batch.Active && batch.Confirmed == 0 && batch.Skipped == 1 && desk.SellCalls == 0 && desk.Journal.Count == 0,
                "resume checks the live stack before creating an intent");
        }

        foreach (bool logout in new[] { false, true })
        {
            var desk = new Desk();
            desk.Bags[1] = [First];
            var batch = new Batch(desk);
            batch.Start([Line(1, First)], 0);
            batch.Tick(1); batch.Tick(2); batch.Pause(3);
            if (logout) batch.Logout();
            else { batch.Stop(); batch.Stop(); }
            batch.Resume(20_000); batch.Tick(50_000);
            check(!batch.Active && desk.Releases == 1 && desk.Sales.Count == 0 && desk.Journal.Count == 0 &&
                batch.Message == (logout ? "ChangedCharacter" : "Stopped"), "stop or logout while held");
            batch.Start([Line(1, First)], 60_000);
            check(batch.Active && !batch.PauseRequested && !batch.Paused, "new run resets pause state");
        }
        {
            var desk = new Desk();
            desk.Bags[1] = [First];
            var batch = new Batch(desk);
            batch.Start([Line(1, First)], 0);
            batch.Tick(1); batch.Tick(2); batch.Pause(3);
            desk.Cid = 3;
            batch.Resume(10_000); batch.Tick(10_001);
            check(!batch.Active && batch.Message == "ChangedCharacter" && desk.Sales.Count == 0,
                "wrong character on resume cannot sell");
        }
    }
}
