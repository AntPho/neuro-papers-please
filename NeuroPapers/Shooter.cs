// SHOOTING during an attack.
//

using play.day.border;
using test.auto;

// Shoots at the people Neuro picked during an attack on the border, using the fake mouse.
class Shooter
{
    // The names Neuro sees and picks from.
    public const string Attackers = "attackers", ManInRed = "man in red";
    public const string Rifle = "killing rifle", Tranquilizer = "tranquilizer gun";

    readonly AutoEnv env;
    readonly AutoInput input;
    readonly bool tranq;  // true = tranquilizer gun, false = killing rifle
    readonly AutoSnipeTarget target;
    readonly long deadline = Environment.TickCount64 + 30_000;  // give up after 30 seconds

    // "Constructor": runs when Auto.cs writes new Shooter(...), and remembers what was chosen.
    public Shooter(AutoEnv env, AutoInput input, string gun, string who)
    {
        (this.env, this.input, tranq) = (env, input, gun == Tranquilizer);
        target = who == ManInRed ? AutoSnipeTarget.ManInRed : AutoSnipeTarget.Enemies;
    }

    // The guns she has a key for, and the people she can see
    public static string[] Guns(AutoEnv env) => new[] { (Rifle, "KeyKill"), (Tranquilizer, "KeyTranq") }  // each gun with its key
        .Where(g => env.findDeskItemWithId(g.Item2) != null).Select(g => g.Item1).ToArray();  // only if that key is here

    // If the game can find a man in red to aim at, he is a choice too.
    public static string[] Targets(AutoEnv env) => env.get_border()
        .autoGetNextSnipeWorldPoint(AutoSnipeTarget.ManInRed) != null ? new[] { Attackers, ManInRed } : new[] { Attackers };

    // Call when the fake mouse is idle. Returns true when finished.
    // Each call does one thing: get the gun ready, or fire one shot. Auto.cs keeps calling it.
    public bool Step()
    {
        var border = env.get_border();
        if (Environment.TickCount64 > deadline || !border.autoIsAttackUnderway() && !env.canSnipe()) return true;  // time is up, or the attack is over
        if (!env.canSnipe()) return false; // the gun can't be used yet
        if (border.getSelectedRifleButton()?.isTranq != tranq) // take the key, unlock the gun and pick it up
        {
            var drag = env.getNextSnipeDrag(tranq);
            if (drag != null)
            {
                Plugin.Logger.LogInfo("SHOOT getting the gun ready");
                input.run(drag.toInputAction(0, null!));
            }
            return false;
        }
        // The gun is in hand: aim at the next target, and shoot if it is in view.
        var point = border.autoGetNextSnipeWorldPoint(target);
        if (point != null && env.getSnipePosIsClickable(point))
        {
            Plugin.Logger.LogInfo("SHOOT fires");
            input.run(test.auto.Action.Click(0, point));
        }
        return false;  // not finished: there may be more targets
    }
}
