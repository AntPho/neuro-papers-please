# Guests from Discord

People on your Discord server become travellers in your Papers, Please, with their Discord name and profile picture, while you play.

Only the person who runs the game does this setup, once. It takes a few minutes.

## Setup

1. Install the Neuro Characters mod, version 0.3.0 or newer, in your game.
2. Extract this folder anywhere you like.
3. Double-click `start.bat` and do what it says. It finds your game, opens the right pages on Discord and asks for the token of your bot.

If Windows warns about `start.bat`, click "More info" and "Run anyway".

The token is the password of your bot. Don't show it to anybody, also not on stream. It stays on your PC, in `token.txt`.

## Every time you play

Double-click `start.bat` and keep the window open. Use the same PC as the game.

| Command | For | What it does |
|---|---|---|
| `/passport` | everybody | Shows the rules of today and asks for your country. Then a form opens: what is wrong with your papers (only what is possible for that country today) and what kind of traveller you are. Something is chosen in it already, so you can send it right away |
| `/results` | moderators, once | Tells in that channel who was picked and how it went |
| `/reset` | moderators | Empties the draw and the queue of the game, so everybody can sign up again |

Moderators are the people who can manage messages on your server.

You don't have to check anything while you play. 2 minutes after the first person signed up, 3 people are picked at random. The next 3 are picked when those have been at the booth. You can change both numbers in `settings.json`; start the bot again after that.

People can only choose from lists. The one thing that is their own is their Discord name (only the letters) and their profile picture, so the rules of your server for those count here too.

Guests can come from day 3, not in endless mode. What the travellers say is in `lines.js`. You can open it with Notepad and add your own.

## If something is wrong

- **The commands don't show up:** press Ctrl+R in Discord.
- **"The border is closed":** the game isn't open, or you are on day 1 or 2.
- **Someone doesn't come:** look in `BepInEx\plugins\NeuroCharacters\guests` in the folder of the game. In `failed` are forms that the game couldn't use; `BepInEx\LogOutput.log` says why.
- **You want another bot or the game moved:** delete `token.txt` or `settings.json` and start again.

## What it keeps

The bot only sees its own commands and forms, never what people write in the chat. The forms and pictures stay on your PC: first in `waiting`, and when they are picked in the `guests` folder of the mod. You can delete what is in `guests\done` whenever you like.
