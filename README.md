# Neuro Papers, Please

A mod that lets [Neuro-sama](https://github.com/VedalAI/neuro-sdk) (or another AI) play **Papers, Please**.

The AI reads the papers as text and picks what to do. The mod then does it on screen with a fake mouse, like a real player: inspecting, stamping, calling the next person and paying the bills in the evening.

The AI opens every document itself. It can choose several at once, and they stay on the desk until the person leaves. The rulebook is opened in the morning, and after that it only comes out for an inspection. When it isn't needed, it goes back into its slot. If it does nothing for a while, it has to choose something. It can approve or deny whenever it wants.

The AI also starts the day and calls every traveller itself, with `start_day` and `call_next_traveller`. If it doesn't do that for about 40 seconds, the mod does it, so the game never stands still.

Stamping goes in steps. `approve` and `deny` only place the stamp, and the papers stay on the desk until the AI uses `return_documents`. In between it can still inspect. An approval can be changed to a denial, but not the other way around, because the game counts a passport with both stamps as denied. From day 18 the game gives a citation for a denial without a reason stamp. That stamp (`stamp_reason`) can be tried at any time, but only works after inspecting a discrepancy. The mod reminds the AI of that rule once, but never tells it whether a person is allowed in.

Plaques are read and then hung on the wall right away. Other things the AI may keep, such as a pennant or a photo, only go on the wall if it chooses `hang_up`, and `take_down` removes them again.

> **Work in progress.** A scripted player has played every day of the story. A real AI has mostly played the first days.

## Custom characters

An optional second mod adds Neuro, Evil, Camila, Crelly and other characters to the queue. They come on a random day with a random passport, and often something is wrong with their papers. See [how to install it](#custom-characters-optional).

| Neuro and Crelly | Evil and Camila |
|---|---|
| [![Neuro is denied, Crelly is allowed](media/neuro-and-crelly.gif)](media/neuro-and-crelly.mp4) | [![Evil is allowed, Camila is denied](media/evil-and-camila.gif)](media/evil-and-camila.mp4) |
| The photo in Neuro's passport is Vedal. | Camila has to be searched, and she hides a gun. |

Click a preview for the full video. These are test recordings: the game runs about 3x too fast, the visitors were chosen for the test, and a script made the decisions instead of an AI.

## Guests from Discord

With the second mod and a small Discord bot, people on your server can become travellers while you play. They type `/passport`, see the rules of the day, and choose a country and what is wrong with their papers. Some of them are picked at random and come to the booth with their Discord name and profile picture. The AI isn't told what they chose.

To set it up, download `NeuroGuests-Discord-<version>.zip` from [Releases](https://github.com/AntPho/neuro-papers-please/releases), extract it anywhere and double-click `start.bat`. See its [README](DiscordBot/README.md).

## How to run

You need Windows and **Papers, Please** on Steam.

1. **Install the mod:** download `NeuroPapers-<version>.zip` from [Releases](https://github.com/AntPho/neuro-papers-please/releases) and extract it into the game folder, next to `PapersPlease.exe`. BepInEx, the mod loader, is included.
2. **Start a Neuro server** on port 8000, such as [Gary](https://github.com/Govorunb/gary), [Tony](https://github.com/Pasu4/neuro-api-tony) or Randy.
3. **Start the game.** The first start takes longer than normal and needs internet, because BepInEx has to prepare the game for mods.

**Press F8 to play yourself**, and F8 again to give control back to the AI. This works everywhere, also in the menus.

The mod loads your latest save and starts working, up to the end of the story. If you have no save yet, it starts a new story.

**When the AI loses, it plays that day again by itself**, or the day before if the mistake was made there. At the start it hears what went wrong last time. If the story ends on the same day again, it goes back one day further each time, because some days can't be won any more, for example without money. Press F8 to stop it.

- **Back up your saves first**, because the mod plays on them: `%APPDATA%\3909\PapersPlease`
- To find the game folder: right-click the game in Steam > Manage > Browse local files.
- To uninstall, remove `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `changelog.txt`, `NeuroPapers-LICENSE.txt`, `dotnet` and `BepInEx` from the game folder.

## Custom characters (optional)

1. Install the main mod first, with the steps above. It includes BepInEx, which the characters need too.
2. Close the game.
3. Download `NeuroCharacters-<version>.zip` from [Releases](https://github.com/AntPho/neuro-papers-please/releases) and extract it into the same game folder. The files end up in `BepInEx\plugins\NeuroCharacters`.
4. Start the game. They also come when you play yourself.

Each of them can come from day 3 to 30, with a 10% chance per day. They can come back on other days, but never twice on the same day.

Every character has a folder in `BepInEx\plugins\NeuroCharacters\characters`. Restart the game after changing something.

- **Change when they come:** edit the first lines of `character.txt`. For example, `days 5` and `chance 100` means always on day 5. With `once yes` they only visit once per story.
- **Remove one character:** delete their folder. The folders `turtle` and `bread` are only used as wrong photos, and `calensk` changes how the guard looks and talks.
- **Remove all of them:** delete the `NeuroCharacters` folder. Your saves keep working.

## Settings

The first start makes `BepInEx\config\NeuroPapers.cfg` in the game folder. Restart the game after changing it.

| Setting | Default | What it does |
|---|---|---|
| `StartPlaying` | true | Whether the AI takes control when the game starts. With false, you play until you press the key. |
| `SwitchKey` | F8 | The key that switches between you and the AI. |
| `FreeActions` | true | The AI hears what is new and acts when it wants. If it does nothing it is poked now and then, and in the end it has to choose. With false, it has to choose right away every time. |
| `OpenDocuments` | true | The AI opens every document itself. With false the mod opens them, which costs fewer AI requests. |
| `PokeSeconds` | 6 | About how many seconds the AI gets to react before it is poked. After something silent, such as a paper, the first poke already comes after about 2 seconds. While the AI does nothing, the next ones take twice as long. Every poke can cost an AI request, so use more seconds with a free model. |
| `ForceSeconds` | 20 | Seconds without an action until it has to choose. Only counts while it can act. |
| `MenuSeconds` | 2 | How many seconds the main menu waits before every click, so people can follow it. 0 = as fast as possible. |
| `SlowShift` | true | The clock of the working day slows down step by step while the AI could do something but doesn't, so talking costs less of the day. It is normal again as soon as the AI acts. After losing because of money, it is also 10 to 30% slower until the AI gets past that day. |
| `RepeatRules` | true | Every traveller comes with the whole message again: the rules of today, the date, the wanted list and the papers. `false` = only with what is new, which costs fewer tokens. |
| `Hints` | false | Gives advice on how to check people. Meant for smaller AIs that make many mistakes. |
| `FastTest` | false | Runs the game about 3x too fast, for testing. |

The mod connects to `ws://localhost:8000`, or to the address in the `NEURO_SDK_WS_URL` environment variable.

## Problems

Look in `BepInEx\LogOutput.log` first. Lines from the mod contain `Neuro Papers`.

| Problem | What to do |
|---|---|
| The mod does nothing, or `no server` | There is no Neuro server, so you have control. Start the server, and the AI takes over within a few seconds. You don't have to restart the game. If the server is running, press F8. |
| `no answer after 20 s` | The server is paused, or its AI has reached a limit. Free OpenRouter models have a daily limit, and five days in the game take about 80 requests. The mod asks two more times and then stops. |
| The AI only waits or talks | In Gary, turn off the options that let the AI do nothing or talk instead of acting. |
| The AI keeps losing the same day | Press F8 and play that day yourself, or load an earlier day in the menu. Then press F8 again. |
| The characters never come | Look for `Neuro Characters` lines in the log. If there are none, check that `BepInEx\plugins\NeuroCharacters\NeuroCharacters.dll` is in the game folder. |
| No `Neuro Papers` lines | Check that `BepInEx\plugins\NeuroPapers.dll` is in the game folder. |

---

## Building from source

You need the .NET SDK 6 or newer, and the game with BepInEx in it. The easiest way is to do steps 1 and 3 above first: the first start makes the files in `BepInEx\interop` that the build needs.

1. Clone this repository.
2. Set `GameDir` in [NeuroPapers.csproj](NeuroPapers/NeuroPapers.csproj) to your game folder.
3. Close the game and build. This also copies the mod into the game:

   ```
   dotnet build NeuroPapers/NeuroPapers.csproj
   ```

The custom characters are a mod of their own, in [NeuroCharacters](NeuroCharacters/Plugin.cs). To build that one:

1. Extract `NeuroCharacters-<version>.zip` from [Releases](https://github.com/AntPho/neuro-papers-please/releases) into the game folder. The pictures and texts of the characters are only in there, because the artwork isn't covered by the license of this repository.
2. Set `GameDir` in [NeuroCharacters.csproj](NeuroCharacters/NeuroCharacters.csproj) too.
3. Close the game and build. This copies `NeuroCharacters.dll` into the game:

   ```
   dotnet build NeuroCharacters/NeuroCharacters.csproj
   ```

To make the zip for a release of the main mod, run `powershell -ExecutionPolicy Bypass -File make-release.ps1`. It ends up in the `release` folder.

## Testing on copied saves

Copy your saves somewhere else and start the game on the copy, in PowerShell from the game folder:

```powershell
$env:NEURO_TEST_DAY = "9"
$env:NEURO_STORY_FILE = "C:\temp\test-story.json"
.\PapersPlease.exe nosteam savedir C:\temp\copied-saves
```

| Environment variable | What it does |
|---|---|
| `NEURO_TEST_DAY` | Loads the save of this day instead of the latest one, until the AI loses. `1` starts a new game, the saves stay. |
| `NEURO_SKIP_DAY` | Jumps to this day right after loading |
| `NEURO_SKIP_TRAVELER` | Jumps to a visitor by the game's own name, such as `RESISTER` |
| `NEURO_TEST_VISITORS` | Puts these visitors at the front of the queue, such as `TIME_BOMBER,PRISON_GUARD_BOMB` on day 15 |
| `NEURO_SKIP_END` | Jumps to an ending. The log lists the possible names. |
| `NEURO_STORY_FILE` | Where the memory of special visitors is kept |

## The code

Start with `Tick` in `Auto.cs`: it runs every frame and calls everything else.

| File | What it does |
|---|---|
| `Plugin.cs`, `Settings.cs` | Start the mod, read the settings |
| `Auto.cs` | Main loop: decides what to do next and moves the fake mouse |
| `Neuro.cs` | Connection with Neuro: questions and decisions |
| `Desk.cs` | Turns the papers in the booth into text |
| `Inspector.cs` | Compares two facts in inspect mode |
| `PaperReader.cs` | Opens papers on the desk and turns their pages |
| `Mover.cs` | Drags things to the wall or back to the counter |
| `Shooter.cs` | Shooting during attacks |
| `Outside.cs` | Tells the AI what can be seen outside during an attack |
| `Bomb.cs` | Disarming the time bomb of day 15 |
| `Looks.cs` | Describes the traveller, photos and seals in words |
| `Print.cs` | The words that are drawn into pictures, such as notes and small print |
| `Night.cs` | The bills in the evening |
| `Menu.cs` | Title screen, loading a save or starting a new story, newspaper, going back after losing |
| `Story.cs` | Remembers special visitors, and why a day was lost |

The AI only knows what has been on screen, from that moment on. It gets the text of a paper when the paper is opened on the desk, and hears what people say as they say it. It can open the rulebook again to check the rules. From day 14 the page with wanted criminals stays open at the right, and the AI hears if one of the pictures looks like the person. Pictures are described in words, such as "looks like a woman, about 170 cm tall" or "this photo looks different from the person". Wrong dates, names, numbers and cities it has to find itself.

[How the mod talks to the AI](HOW-IT-TALKS.md) shows every message in order, with real examples, and when each action is available. Handy for giving feedback too.

## Thanks

A big thank you to **vituha**, who tested the mod again and again and gave detailed feedback. Many of the improvements since the first versions come from those ideas.

## License

[MIT](LICENSE). The zip also contains [BepInEx](https://github.com/BepInEx/BepInEx), which has its own license (LGPL-2.1).

This is a fan project, not made by the makers of Papers, Please or Neuro-sama. The custom characters and their artwork belong to their creators and are not covered by the MIT license. Neuro-sama's design and art are by @annytf.
