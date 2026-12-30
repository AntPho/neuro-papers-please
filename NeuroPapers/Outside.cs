// WHAT HAPPENS OUTSIDE: attacks on the border.
//

using HarmonyLib;  // changes the game while it runs

// On the first days Neuro has no gun, so she isn't asked anything during an attack. These patches tell her what
// can be seen outside. Harmony runs a Postfix right after the function of the game with that name.
[HarmonyPatch(typeof(play.day.border.Border))]
static class OutsidePatches
{
    [HarmonyPostfix, HarmonyPatch("sendRunner")]
    static void Runner() => Auto.Outside("Somebody climbs over the wall and runs towards the guards!");

    [HarmonyPostfix, HarmonyPatch("sendRunnerShot")]
    static void RunnerShot() => Auto.Outside("Somebody climbs over the wall and runs towards the guards!");

    [HarmonyPostfix, HarmonyPatch("sendBikeAttack")]
    static void Bike() => Auto.Outside("Attackers come on a motorbike!");

    [HarmonyPostfix, HarmonyPatch("sendBikeAttackShot")]
    static void BikeShot() => Auto.Outside("Attackers come on a motorbike!");

    [HarmonyPostfix, HarmonyPatch("sendBikeRunner")]
    static void BikeRunner() => Auto.Outside("Attackers come on a motorbike, and somebody runs towards the guards!");

    [HarmonyPostfix, HarmonyPatch("sendTruck")]
    static void Truck() => Auto.Outside("A truck drives at the border at full speed!");

    [HarmonyPostfix, HarmonyPatch("throwGrenade")]
    static void Grenade() => Auto.Outside("An attacker throws a bomb!");

    [HarmonyPostfix, HarmonyPatch("spawnExplosion")]
    static void Explosion() => Auto.Outside("There is an explosion!");

    // The boss arrives by car, at the start of days 10, 20 and 30. This runs just before Auto.cs notices the new day.
    [HarmonyPostfix, HarmonyPatch("sendBoss")]
    static void Boss() => Auto.BossSent = true;

    // The guards take the person out of the booth.
    [HarmonyPostfix, HarmonyPatch("booth_onDetaineeLeaves")]
    static void Detained() => Auto.Happened("Traveller was detained.");

    // Things that people outside do on their way. On days 6 and 12 somebody blows himself up between the guards. The game
    // doesn't count that as an attack, but the siren goes and the booth is closed.
    [HarmonyPrefix, HarmonyPatch("person_onEvent")]
    static void Event(string __1)
    {
        if (__1 == "bomber-alarm") Auto.Bomber = true;
    }

    // __1 is the text in the bubble. The guards usually shout OUT! at the person they take away.
    [HarmonyPostfix, HarmonyPatch("showPersonSpeech")]
    static void Speech(string __1)
    {
        Plugin.Logger.LogInfo($"OUTSIDE speech {__1}");
        if (Auto.Bomber) Auto.Outside($"Somebody outside shouts: {__1}");
        else if (Auto.Detaining && __1 == "OUT!") Auto.Happened($"Guard: {__1}");
    }
}
