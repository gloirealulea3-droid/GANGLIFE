// Gang Life - gang system for GTA V SINGLE PLAYER (ScriptHookVDotNet 3, source script).
// Keys: F2 or Numpad 1 opens/closes the menu. Numpad 4 = up, Numpad 6 = down, Numpad 5 = select.
// Arrow keys and Enter also work. Progress is lost when you close the game.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

public class GangLife : Script
{
    class Gang
    {
        public string Name, Group, Turf;
        public Vector3 Hq;
        public float Radius;
        public VehicleHash Car;
        public BlipColor Color;
        public Blip Blip;
    }

    // Territory positions are approximate.
    Gang[] gangs = {
        new Gang { Name = "Families", Group = "AMBIENT_GANG_FAMILY", Turf = "Grove Street", Hq = new Vector3(-14f, -1443f, 31f), Radius = 300f, Car = VehicleHash.Manana, Color = BlipColor.Green },
        new Gang { Name = "Ballas", Group = "AMBIENT_GANG_BALLAS", Turf = "Davis", Hq = new Vector3(118f, -1922f, 21f), Radius = 300f, Car = VehicleHash.Buccaneer, Color = BlipColor.Blue },
        new Gang { Name = "Vagos", Group = "AMBIENT_GANG_MEXICAN", Turf = "Rancho", Hq = new Vector3(460f, -1810f, 28f), Radius = 260f, Car = VehicleHash.Tornado, Color = BlipColor.Yellow },
        new Gang { Name = "Lost MC", Group = "AMBIENT_GANG_LOST", Turf = "Clubhouse hills", Hq = new Vector3(982f, -102f, 75f), Radius = 350f, Car = VehicleHash.Daemon, Color = BlipColor.Red }
    };

    static readonly string[] RankNames = { "Newcomer", "Soldier", "Enforcer", "Lieutenant", "Shot Caller", "Boss" };
    static readonly int[] RankReq = { 0, 100, 300, 700, 1500, 3000 };
    static readonly int[] MaxCrew = { 0, 1, 2, 4, 5, 6 };
    static readonly string[] Unlocks = { "", "gang vehicles and 1 recruit", "HQ teleport and 2 recruits", "meetings and 4 recruits", "5 recruits", "6 recruits" };

    int gi = -1, lastRank, nextOffer, nextEvent, nextScan;
    int[] repOf = new int[4];
    bool menuOpen, follow = true, meeting, showTurf, hasOrig;
    int sel;
    float turfTimer, greetTimer;
    RelationshipGroup orig;
    List<Ped> crew = new List<Ped>();
    HashSet<int> done = new HashSet<int>(), greeted = new HashSet<int>();
    Random rng = new Random();

    // Activity state
    bool offered, active;
    int mType, mCount, mNeed, mDeadline;
    Vector3 mDest;
    string mText = "";

    const int ItemCount = 11;
    bool evOk, announced;
    MethodInfo ikp;
    Type keyType;
    int[] watch = { 113, 97, 71, 100, 102, 101, 38, 40, 13 };
    Dictionary<int, bool> prevKey = new Dictionary<int, bool>();

    public GangLife()
    {
        Tick += OnTick;
        try
        {
            EventInfo ev = typeof(Script).GetEvent("KeyDown");
            Delegate kd = Delegate.CreateDelegate(ev.EventHandlerType, this, typeof(GangLife).GetMethod("OnKeyRaw", BindingFlags.Instance | BindingFlags.NonPublic));
            ev.AddEventHandler(this, kd);
            evOk = true;
        }
        catch (Exception) { evOk = false; }
        try
        {
            foreach (MethodInfo m in typeof(Game).GetMethods())
            {
                ParameterInfo[] ps = m.GetParameters();
                if (m.Name == "IsKeyPressed" && ps.Length == 1 && ps[0].ParameterType.IsEnum) { ikp = m; keyType = ps[0].ParameterType; break; }
            }
        }
        catch (Exception) { }
        Aborted += (s, e) => ShowTerritory(false);
        Interval = 0;
        nextOffer = Game.GameTime + 90000;
        nextEvent = Game.GameTime + 60000;
    }

    void Say(string t) { GTA.UI.Screen.ShowSubtitle(t, 4500); }
    RelationshipGroup G(int i) { return new RelationshipGroup(Game.GenerateHash(gangs[i].Group)); }
    int Rep() { return gi >= 0 ? repOf[gi] : 0; }
    void AddRep(int n) { if (gi >= 0) repOf[gi] = Math.Max(0, repOf[gi] + n); }
    int Rank() { int r = 0; for (int i = 0; i < RankReq.Length; i++) if (Rep() >= RankReq[i]) r = i; return r; }

    // Key codes: F2=113, Numpad1=97, G=71, Numpad4=100, Numpad6=102, Numpad5=101, Up=38, Down=40, Enter=13
    void OnKeyRaw(object sender, EventArgs e)
    {
        int k = Convert.ToInt32(e.GetType().GetProperty("KeyCode").GetValue(e, null));
        HandleKey(k);
    }

    void HandleKey(int k)
    {
        if (k == 113 || k == 97 || k == 71) { menuOpen = !menuOpen; return; }
        if (!menuOpen) return;
        if (k == 100 || k == 38) sel = (sel + ItemCount - 1) % ItemCount;
        if (k == 102 || k == 40) sel = (sel + 1) % ItemCount;
        if (k == 101 || k == 13) Act(sel);
    }

    void PollKeys()
    {
        if (ikp == null) return;
        foreach (int k in watch)
        {
            bool now = false;
            try { now = (bool)ikp.Invoke(null, new object[] { Enum.ToObject(keyType, k) }); } catch (Exception) { }
            bool was; prevKey.TryGetValue(k, out was);
            if (now && !was) HandleKey(k);
            prevKey[k] = now;
        }
    }

    void Act(int i)
    {
        Ped p = Game.Player.Character;
        if (i == 0) { Join((gi + 1) % gangs.Length); return; }
        if (gi < 0) { Say("Join a gang first."); return; }
        int r = Rank();
        switch (i)
        {
            case 1: Recruit(p); break;
            case 2: ToggleFollow(p); break;
            case 3:
                if (r < 3) { Say("Meetings unlock at Lieutenant."); break; }
                meeting = true; follow = false;
                foreach (Ped c in crew) if (c.Exists()) { p.PedGroup.Remove(c); c.Task.GoTo(gangs[gi].Hq); }
                Function.Call(Hash.SET_NEW_WAYPOINT, gangs[gi].Hq.X, gangs[gi].Hq.Y);
                Say("Meeting called. Your crew is heading to the HQ.");
                break;
            case 4:
                meeting = false; follow = true;
                foreach (Ped c in crew) if (c.Exists()) p.PedGroup.Add(c, false);
                Say("Meeting over. Your crew follows you again.");
                break;
            case 5:
                Function.Call(Hash.SET_NEW_WAYPOINT, gangs[gi].Hq.X, gangs[gi].Hq.Y);
                Say("Waypoint set to your HQ in " + gangs[gi].Turf + ".");
                break;
            case 6:
                if (r < 2) { Say("HQ teleport unlocks at Enforcer."); break; }
                p.Position = gangs[gi].Hq + new Vector3(0f, 0f, 1f);
                Say("Welcome to the HQ.");
                break;
            case 7:
                if (r < 1) { Say("Gang vehicles unlock at Soldier."); break; }
                Vehicle v = World.CreateVehicle(gangs[gi].Car, p.Position + p.ForwardVector * 5f, p.Heading);
                if (v != null) Say("Your " + gangs[gi].Name + " ride is here.");
                break;
            case 8: Accept(); break;
            case 9: showTurf = !showTurf; ShowTerritory(showTurf); break;
            case 10: Leave(p); break;
        }
    }

    void Join(int idx)
    {
        Ped p = Game.Player.Character;
        if (!hasOrig) { orig = p.RelationshipGroup; hasOrig = true; }
        gi = idx;
        p.RelationshipGroup = G(gi);
        G(gi).SetRelationshipBetweenGroups(G(gi), Relationship.Companion, true);
        for (int i = 0; i < gangs.Length; i++)
            if (i != gi) G(gi).SetRelationshipBetweenGroups(G(i), Relationship.Hate, true);
        lastRank = Rank();
        Say("You joined the " + gangs[gi].Name + ". Rank: " + RankNames[lastRank] + ".");
    }

    void Leave(Ped p)
    {
        if (hasOrig) p.RelationshipGroup = orig;
        foreach (Ped c in crew) if (c.Exists()) { p.PedGroup.Remove(c); c.Task.WanderAround(); }
        crew.Clear();
        gi = -1; active = false; offered = false; meeting = false;
        Say("You left the gang.");
    }

    void Recruit(Ped p)
    {
        crew.RemoveAll(c => c == null || !c.Exists() || c.IsDead);
        if (crew.Count >= MaxCrew[Rank()]) { Say("Crew " + crew.Count + "/" + MaxCrew[Rank()] + ". Rank up for more."); return; }
        Ped best = null;
        float bd = 12f;
        foreach (Ped n in World.GetNearbyPeds(p, 12f))
        {
            if (n == p || !n.IsHuman || n.IsDead || n.IsInVehicle() || crew.Contains(n)) continue;
            float d = n.Position.DistanceTo(p.Position);
            if (d < bd) { bd = d; best = n; }
        }
        if (best == null) { Say("Nobody close enough to recruit."); return; }
        best.IsPersistent = true;
        best.Task.ClearAllImmediately();
        best.RelationshipGroup = G(gi);
        best.Weapons.Give(WeaponHash.Pistol, 150, true, true);
        Function.Call(Hash.SET_PED_NEVER_LEAVES_GROUP, best, true);
        crew.Add(best);
        if (follow) p.PedGroup.Add(best, false);
        Say("Recruited. Crew: " + crew.Count + "/" + MaxCrew[Rank()]);
    }

    void ToggleFollow(Ped p)
    {
        follow = !follow;
        foreach (Ped c in crew)
        {
            if (!c.Exists()) continue;
            if (follow) p.PedGroup.Add(c, false);
            else { p.PedGroup.Remove(c); c.Task.WanderAround(); }
        }
        Say(follow ? "Your crew follows you." : "Your crew stays put.");
    }

    void ShowTerritory(bool show)
    {
        for (int i = 0; i < gangs.Length; i++)
        {
            Gang g = gangs[i];
            if (show && g.Blip == null)
            {
                g.Blip = World.CreateBlip(g.Hq, g.Radius);
                g.Blip.Color = g.Color;
                g.Blip.Alpha = 90;
            }
            else if (!show && g.Blip != null) { g.Blip.Delete(); g.Blip = null; }
        }
    }

    void OfferActivity()
    {
        mType = rng.Next(2);
        offered = true;
        if (mType == 0) { mNeed = 3; mText = "Take down 3 rival gang members"; }
        else
        {
            int t = rng.Next(gangs.Length);
            if (t == gi) t = (t + 1) % gangs.Length;
            mDest = gangs[t].Hq; mNeed = 1;
            mText = "Scout " + gangs[t].Turf + " (" + gangs[t].Name + " turf)";
        }
        Say("Gang member: new activity - " + mText + ". Menu > Accept activity.");
    }

    void Accept()
    {
        if (!offered) { Say("No activity offered right now."); return; }
        offered = false; active = true; mCount = 0;
        mDeadline = Game.GameTime + 240000;
        if (mType == 1) Function.Call(Hash.SET_NEW_WAYPOINT, mDest.X, mDest.Y);
        Say("Activity started: " + mText + ". You have 4 minutes.");
    }

    void Finish(bool win)
    {
        active = false;
        if (win) { AddRep(60); Game.Player.Money += 500; Say("Activity done! +60 rep, +$500."); }
        else { AddRep(-10); Say("Activity failed. -10 rep."); }
    }

    void RandomEvent()
    {
        switch (rng.Next(5))
        {
            case 0: Say("Event: a rival crew was spotted near " + gangs[rng.Next(gangs.Length)].Turf + "."); break;
            case 1: Say("Event: police are sweeping near your HQ. Lay low."); break;
            case 2: Game.Player.Money += 300; Say("Event: your crew found a cash stash. +$300."); break;
            case 3: Say("Event: a member wants to meet at the HQ."); break;
            default: AddRep(5); Say("Event: the neighborhood respects you. +5 rep."); break;
        }
    }

    void OnTick(object sender, EventArgs e)
    {
        Ped p = Game.Player.Character;
        if (p == null || !p.Exists()) return;
        float dt = Game.LastFrameTime;
        if (!announced) { announced = true; Say("GangLife loaded. Menu: Numpad 1, F2 or G (" + (evOk ? "events" : ikp != null ? "polling" : "no keys!") + ")"); }
        if (!evOk) PollKeys();

        if (gi >= 0)
        {
            int r = Rank();
            if (r > lastRank) Say("Promoted to " + RankNames[r] + "! Unlocked: " + Unlocks[r] + ".");
            lastRank = r;

            if (p.Position.DistanceTo(gangs[gi].Hq) < gangs[gi].Radius)
            {
                turfTimer += dt;
                if (turfTimer >= 5f) { turfTimer = 0f; AddRep(1); }
            }
            greetTimer += dt;

            if (!active && !offered && Game.GameTime > nextOffer) { OfferActivity(); nextOffer = Game.GameTime + 150000; }
            if (Game.GameTime > nextEvent) { RandomEvent(); nextEvent = Game.GameTime + 90000 + rng.Next(90000); }
            if (active)
            {
                if (mType == 1 && p.Position.DistanceTo(mDest) < 60f) Finish(true);
                else if (mType == 0 && mCount >= mNeed) Finish(true);
                else if (Game.GameTime > mDeadline) Finish(false);
            }
            if (Game.GameTime > nextScan) { nextScan = Game.GameTime + 500; Scan(p); }
            DrawHud(p);
        }
        if (menuOpen) DrawMenu();
    }

    void Scan(Ped p)
    {
        foreach (Ped n in World.GetNearbyPeds(p, 120f))
        {
            if (n == p || !n.Exists() || !n.IsHuman) continue;
            int h = n.Handle;
            if (n.IsDead)
            {
                if (done.Contains(h)) continue;
                done.Add(h);
                if (!n.HasBeenDamagedBy(p)) continue;
                if (n.RelationshipGroup == G(gi)) { AddRep(-20); Say("You hit your own gang. -20 rep."); continue; }
                for (int i = 0; i < gangs.Length; i++)
                    if (i != gi && n.RelationshipGroup == G(i))
                    {
                        AddRep(10);
                        if (active && mType == 0) mCount++;
                        Say("Rival down. +10 rep.");
                        break;
                    }
            }
            else if (n.RelationshipGroup == G(gi) && !crew.Contains(n) && !greeted.Contains(h) && n.Position.DistanceTo(p.Position) < 8f)
            {
                greeted.Add(h);
                n.Task.LookAt(p, 3000);
                if (greetTimer > 20f) { greetTimer = 0f; Say("A " + gangs[gi].Name + " member recognizes you."); }
            }
        }
        if (done.Count > 600) { done.Clear(); greeted.Clear(); }
    }

    string TurfName(Ped p)
    {
        for (int i = 0; i < gangs.Length; i++)
            if (p.Position.DistanceTo(gangs[i].Hq) < gangs[i].Radius) return gangs[i].Turf + " (" + gangs[i].Name + ")";
        return "neutral ground";
    }

    void Txt(string t, float x, float y, float s, Color c)
    {
        new TextElement(t, new PointF(x, y), s, c, GTA.UI.Font.ChaletLondon, Alignment.Left).Draw();
    }

    void DrawHud(Ped p)
    {
        int r = Rank();
        string next = r < RankReq.Length - 1 ? " / " + RankReq[r + 1] : "";
        Txt(gangs[gi].Name + " | " + RankNames[r] + " | Rep " + Rep() + next + " | Crew " + crew.Count + "/" + MaxCrew[r], 20f, 70f, 0.4f, Color.White);
        string act = active ? "Activity: " + mText + (mType == 0 ? " (" + mCount + "/" + mNeed + ")" : "") : (offered ? "Activity offered: open the menu" : "No activity");
        Txt("Territory: " + TurfName(p) + " | " + act, 20f, 92f, 0.36f, Color.LightGray);
    }

    void DrawMenu()
    {
        string[] items = {
            "Gang: " + (gi < 0 ? "none (5 to join)" : gangs[gi].Name + " (5 for next)"),
            "Recruit nearest person",
            "Following: " + (follow ? "ON" : "OFF"),
            "Call meeting at HQ",
            "End meeting",
            "Waypoint to HQ",
            "Teleport to HQ",
            "Spawn gang vehicle",
            "Accept activity",
            "Territory map: " + (showTurf ? "ON" : "OFF"),
            "Leave gang"
        };
        new ContainerElement(new PointF(20f, 130f), new SizeF(340f, 44f + 22f * ItemCount), Color.FromArgb(180, 0, 0, 0)).Draw();
        Txt("Gang menu (F2 / Numpad 1 closes)", 30f, 136f, 0.4f, Color.White);
        for (int i = 0; i < ItemCount; i++)
            Txt((i == sel ? "> " : "   ") + items[i], 30f, 160f + 22f * i, 0.38f, i == sel ? Color.Yellow : Color.White);
    }
}
