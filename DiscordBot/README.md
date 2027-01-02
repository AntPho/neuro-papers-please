# Guests from Discord

People on your Discord server become travellers in your Papers, Please, with their own name, lines and profile picture, while you play.

Only the person who runs the game does this setup, once. It takes a few minutes.

## Setup

1. Install the Neuro Characters mod in your game.
2. Extract this folder anywhere you like.
3. Double-click `start.bat` and do what it says. It finds your game, opens the right pages on Discord and asks for the token of your bot.

If Windows warns about `start.bat`, click "More info" and "Run anyway".

The token is the password of your bot. Don't show it to anybody, also not on stream. It stays on your PC, in `token.txt`.

## Every time you play

Double-click `start.bat` and keep the window open. Use the same PC as the game.

| Command | For | What it does |
|---|---|---|
| `/passport` | everybody | Opens the form. Everything is filled in already, so one click is enough. You can change your name, your country and what kind of traveller you are |
| `/guests` | moderators | Shows who wants to enter, with a button to let them in the queue and one to reject them |
| `/results` | moderators | Tells in that channel who was let in, refused or detained |

Moderators are the people who can manage messages on your server.

Guests come from day 3, not in endless mode. Everybody can have one visitor at a time. They choose what is wrong with their papers, and the game uses one of those that is possible on that day. If none is, their papers are right. The moderator and the person at the booth don't get told.

What the travellers say is in `lines.js`. You can open it with Notepad and add your own.

## If something is wrong

- **The commands don't show up:** press Ctrl+R in Discord.
- **Someone doesn't come:** look in `BepInEx\plugins\NeuroCharacters\guests` in the folder of the game. In `failed` are forms that the game couldn't use; `BepInEx\LogOutput.log` says why.
- **You want another bot or the game moved:** delete `token.txt` or `settings.json` and start again.

## What it keeps

The bot only sees its own commands and forms, never what people write in the chat. The forms and pictures stay on your PC: first in `waiting`, and after approval in the `guests` folder of the mod. You can delete what is in `guests\done` whenever you like.
