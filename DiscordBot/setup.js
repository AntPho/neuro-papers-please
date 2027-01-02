// Asks for what the bot needs, the first time it starts: the folder of the game and the token of the bot.
// Both are saved next to this file, in settings.json and token.txt. Delete one of them to be asked again.
const fs = require('fs'), path = require('path'), readline = require('readline');
const { execFileSync, spawn } = require('child_process');

const settingsFile = process.env.SETTINGS_FILE || path.join(__dirname, 'settings.json');
const tokenFile = process.env.TOKEN_FILE || path.join(__dirname, 'token.txt');
const plugin = game => path.join(game, 'BepInEx/plugins/NeuroCharacters');
const say = (...lines) => console.log(lines.join('\n'));

function ask(question) {
    return new Promise(done => {
        const input = readline.createInterface({ input: process.stdin, output: process.stdout });
        input.on('close', () => process.exit(1));  // the window was closed, or Ctrl+C
        input.question(question, answer => {
            input.removeAllListeners('close');
            input.close();
            done(answer.trim().replace(/^"|"$/g, ''));
        });
    });
}

// Opens a page in the browser. The address is shown too, in case that doesn't work.
function open(address) {
    say('   ' + address);
    if (!process.env.NO_BROWSER) spawn('rundll32', ['url.dll,FileProtocolHandler', address], { detached: true, stdio: 'ignore' }).on('error', () => { }).unref();
}

// ---- The folder of the game ----

// Every folder where Steam puts games.
function steamFolders() {
    if (process.env.STEAM_DIR) return [process.env.STEAM_DIR];
    try {
        const steam = execFileSync('reg', ['query', 'HKCU\\Software\\Valve\\Steam', '/v', 'SteamPath'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).match(/REG_SZ\s+(.+)/)[1].trim();
        const list = fs.readFileSync(path.join(steam, 'steamapps/libraryfolders.vdf'), 'utf8');
        return [steam, ...[...list.matchAll(/"path"\s+"([^"]+)"/g)].map(m => m[1].replace(/\\\\/g, '\\'))];
    } catch { return []; }
}

// Everything in settings.json. The draw can be changed there: after how many minutes, and how many people each time.
async function settings() {
    let all = { game: '', minutes: 2, people: 3 };
    try { all = { ...all, ...JSON.parse(fs.readFileSync(settingsFile, 'utf8')) }; } catch { }
    all.game = process.env.GAME_DIR || await findGame(all.game);
    if (!(all.minutes >= 0)) all.minutes = 2;
    if (!(all.people >= 1)) all.people = 3;
    if (!process.env.GAME_DIR) fs.writeFileSync(settingsFile, JSON.stringify(all, null, 1));
    return all;
}

async function findGame(game) {
    if (!game) game = steamFolders().map(f => path.join(f, 'steamapps/common/PapersPlease')).find(f => fs.existsSync(path.join(f, 'PapersPlease.exe'))) ?? '';
    while (!game || !fs.existsSync(plugin(game))) {
        if (game) say('', `The character mod is not in ${game}`, 'Extract NeuroCharacters into that folder and press Enter, or give another folder.');
        else say('', 'I can\'t find Papers, Please.', 'In Steam: right click on the game, Manage, Browse local files. Copy the address of that folder.');
        game = await ask('Folder of the game: ') || game;
    }
    return game;
}

// ---- The token of the bot ----

// What Discord knows about the bot with this token, or nothing if the token is wrong.
async function look(api, token) {
    const answer = await fetch(api + '/applications/@me', { headers: { Authorization: 'Bot ' + token, 'User-Agent': 'DiscordBot (https://discord.com, 1.0)' }, signal: AbortSignal.timeout(10000) });
    if (answer.status == 401) return;
    if (!answer.ok) throw new Error(`Discord said ${answer.status}`);
    return answer.json();
}

async function makeBot(api) {
    say('', '=== Your own Discord bot, only once ===', '',
        '1. This page opens in your browser. Log in, click "New Application" and give it a name.');
    open('https://discord.com/developers/applications');
    say('2. On the left, click "Bot". Click "Reset Token", and then "Copy".',
        '3. Paste it here with a right click, and press Enter.', '',
        'The token is the password of your bot: never show it to anybody, also not on stream.', '');
    for (; ;) {
        const token = (await ask('Token: ')).replace(/^Bot\s+/i, '');
        console.clear();  // so the token doesn't stay on the screen
        if (!/^[\w-]+\.[\w-]+\.[\w-]+$/.test(token)) { say('That doesn\'t look like a token. It is one long word with two dots in it. Click "Reset Token" and "Copy" again.'); continue; }
        let bot;
        try { bot = await look(api, token); }
        catch (e) { say(`Discord can't be reached (${e.message}). Try again.`); continue; }
        if (!bot) { say('Discord doesn\'t know this token. Click "Reset Token" and "Copy" again.'); continue; }
        fs.writeFileSync(tokenFile, token);
        say(`That works: your bot is called ${bot.name}.`, '',
            '4. Another page opens. Choose your server there, and click "Authorize".');
        open(`https://discord.com/oauth2/authorize?client_id=${bot.id}&permissions=3072&scope=bot+applications.commands`);
        say('');
        await ask('Press Enter when that is done. ');
        say('', 'Done! In Discord:', '   /passport      people sign up, while you play', '   /results       tells in that channel who was picked and how it went', '   /reset         empties the draw and the queue', '');
        return { token, bot };
    }
}

// The token that was saved, or a new one if there is none or if Discord doesn't accept it anymore.
async function findToken(api) {
    const token = fs.existsSync(tokenFile) ? fs.readFileSync(tokenFile, 'utf8').trim() : '';
    let found;
    if (token)
        try {
            const bot = await look(api, token);
            if (bot) found = { token, bot };
            else say('', 'Discord doesn\'t accept the token of your bot anymore, so it needs a new one.');
        } catch { return token; }  // no internet: the bot keeps trying by itself
    found ??= await makeBot(api);
    // Otherwise people of other servers can come into this game
    if (found.bot.bot_public) say('', 'Tip: everybody with the link can add your bot to their own server, and people from there can come into your game too.',
        'To stop that, go to https://discord.com/developers/applications and choose your bot.',
        'Under "Installation" set "Install Link" to "None", and under "Bot" switch "Public Bot" off.', '');
    return found.token;
}

module.exports = { settings, findToken, plugin };
