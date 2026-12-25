using BepInEx;
using BepInEx.Unity.IL2CPP;

[BepInPlugin("you.papers.neuro", "Neuro Papers", "0.1.0")]
public class Plugin : BasePlugin
{
    public override void Load()
    {
        Log.LogInfo("Hello from Arstotzka");
    }
}