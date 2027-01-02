// The Discord side of the guests: people sign up with /passport, some of them are picked at random,
// and then the character mod puts them in the queue of the game (NeuroCharacters/Guests.cs).
// Nobody has to check anything: people only choose from lists, and only their Discord name and profile picture are their own.
// The bot tells who was picked and how it went in the channel where a moderator used /results.
// It needs Node 22 or newer and nothing else. Start it with start.bat. The first time, setup.js asks for what is missing.
// It only gets to see its own commands and forms, never what people write in the chat.
const fs = require('fs'), path = require('path');
const setup = require('./setup.js');
const kinds = require('./lines.js');

const api = process.env.DISCORD_API || 'https://discord.com/api/v10';
let guests;                                                                // the folder where the game looks for them
const waiting = process.env.WAITING_DIR || path.join(__dirname, 'waiting');  // who is in the draw: <number of the person>.json and .png
const countries = { Arstotzka: 'Arstotzka', Antegria: 'Antegria', Impor: 'Impor', Kolechia: 'Kolechia', Obristan: 'Obristan', Republia: 'Republia', UnitedFed: 'United Federation' };
const MODERATOR = 1n << 13n;  // the right to manage messages
const PRIVATE = 64;           // only the person who used the command sees the answer

const log = text => console.log(new Date().toTimeString().slice(0, 8), text);
const files = dir => fs.existsSync(dir) ? fs.readdirSync(dir).filter(f => f.endsWith('.json')).sort() : [];
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));
const pick = list => list[Math.floor(Math.random() * list.length)];

// What the mod wrote about this day, or nothing if the game isn't open.
function today() {
    try {
        const day = read(path.join(guests, 'today.json'));
        process.kill(day.game, 0);  // 0 = only look if that program still runs
        return day;
    } catch { }
}

// ---- Talking to Discord ----

let token = '', app = '';
async function call(method, where, body) {
    const answer = await fetch(api + where, {
        method, body: body && JSON.stringify(body), signal: AbortSignal.timeout(10000),
        headers: { Authorization: 'Bot ' + token, 'Content-Type': 'application/json', 'User-Agent': 'DiscordBot (https://discord.com, 1.0)' },
    });
    // The address of an answer has a secret in it, so it stays out of the log
    if (!answer.ok) throw new Error(`Discord said ${answer.status} to ${method} ${where.split('/')[1]}: ${(await answer.text()).slice(0, 300)}`);
}
const respond = (i, type, data) => call('POST', `/interactions/${i.id}/${i.token}/callback`, { type, data: data && { allowed_mentions: { parse: [] }, ...data } });
const tell = (i, content) => respond(i, 4, { content, flags: PRIVATE });
const edit = (i, data) => call('PATCH', `/webhooks/${app}/${i.token}/messages/@original`, { allowed_mentions: { parse: [] }, ...data });

const commands = [
    { name: 'reset', description: 'Empty the draw and the queue, so everybody can sign up again', contexts: [0], default_member_permissions: String(MODERATOR) },
    { name: 'passport', description: 'Become a traveller in Papers, Please, with your profile picture', contexts: [0] },
    {
        name: 'results', description: 'Tell in this channel who was picked and how it went', contexts: [0], default_member_permissions: String(MODERATOR),
        options: [{ type: 5, name: 'on', description: 'False = stop telling it', required: true }],
    },
];

// ---- /passport: first the country, then the form ----

const RANDOM = 'random';
// The names are the same as in NeuroCharacters/Guests.cs
const mistakes = {
    name: 'The name is different on one paper',
    photo: 'The photo is somebody else',
    expired: 'Something is expired',
    missing: 'I forgot a paper',
    number: 'The passport number is different on one paper',
    story: 'I say something else than my papers',
    hide: 'I hide something under my clothes',
    seal: 'There is a fake seal on it',
};

const rules = day => `**The rules of day ${day.day}**\n${day.rules.map(rule => '- ' + rule).join('\n')}`;

// What can be wrong today with the papers of somebody from there. A surprise country can still become any country.
const possible = (day, country) => Object.keys(mistakes).filter(m => country != 'Arstotzka' && day.foreign.includes(m) || [RANDOM, 'Arstotzka'].includes(country) && day.home.includes(m));

// A form can't change while somebody fills it in, so the country comes before it. Buttons, because those can be used again after closing the form.
function countryButtons(day) {
    const buttons = [[RANDOM, 'Surprise me'], ...Object.entries(countries)].map(([value, label]) => ({ type: 2, style: value == RANDOM ? 1 : 2, label, custom_id: 'country:' + value }));
    return {
        content: `${rules(day)}\n\n**Where are you from?**`, flags: PRIVATE,
        components: [buttons.slice(0, 4), buttons.slice(4)].map(row => ({ type: 1, components: row })),
    };
}

// Something is chosen everywhere already, so pressing the button is enough.
function form(day, country) {
    const choose = (label, description, custom_id, options) => ({ type: 18, label, description, component: { type: 21, custom_id, options } });
    return {
        custom_id: 'form:' + country, title: `Your passport: ${countries[country] ?? 'surprise country'}`,
        components: [
            { type: 10, content: rules(day) },
            choose('What is wrong with your papers?', 'Keep it secret! The person at the booth has to find it.', 'mistake', [
                { value: RANDOM, label: 'Surprise me', default: true }, { value: 'honest', label: 'Nothing, I am honest' },
                ...possible(day, country).map(m => ({ value: m, label: mistakes[m] })),
            ]),
            choose('What kind of traveller are you?', 'This decides what you say.', 'kind',
                Object.entries(kinds).map(([value, k], i) => ({ value, label: k.label, description: k.about, default: i == 0 }))),
        ],
    };
}

// Why somebody can't sign up now, or nothing.
function closed(user) {
    if (!today()) return 'The border is closed: nobody is playing now, or it is one of the first two days. Try again later.';
    if (files(guests).some(f => f.endsWith(`-${user}.json`))) return 'You were picked already, and you are in the queue of the game. Good luck!';
}

async function signUp(i) {
    const user = i.member.user;
    await respond(i, 6);  // Discord wants an answer within 3 seconds, and the picture can take longer. After that the message with the countries changes
    const reason = closed(user.id);
    if (reason) return edit(i, { content: reason, components: [] });
    const day = today(), from = i.data.custom_id.slice(5), values = Object.fromEntries(i.data.components.map(c => c.component).filter(Boolean).map(c => [c.custom_id, c.value]));
    const kind = kinds[values.kind] ?? kinds.polite, mistake = mistakes[values.mistake] || values.mistake == 'honest' ? values.mistake : RANDOM;
    if (mistakes[mistake] && !possible(day, from).includes(mistake)) {
        const again = countryButtons(day);
        return edit(i, { ...again, content: 'A new day started, and that mistake isn\'t possible anymore. Please choose again.\n\n' + again.content, flags: undefined });
    }
    // A surprise country is one where their mistake is possible
    const country = countries[from] ? from : pick(Object.keys(countries).filter(c => !mistakes[mistake] || possible(day, c).includes(mistake)));

    // Their picture on this server, or else their own, or else the one Discord gives to everybody without a picture
    const cdn = process.env.DISCORD_CDN || 'https://cdn.discordapp.com';
    const picture = i.member.avatar ? `${cdn}/guilds/${i.guild_id}/users/${user.id}/avatars/${i.member.avatar}.png?size=512`
        : user.avatar ? `${cdn}/avatars/${user.id}/${user.avatar}.png?size=512` : `${cdn}/embed/avatars/${(BigInt(user.id) >> 22n) % 6n}.png`;
    const answer = await fetch(picture, { signal: AbortSignal.timeout(10000) });
    if (!answer.ok) throw new Error(`no picture: ${answer.status}`);

    // Only the letters that the game has. It makes up a last name, and a first name too if nothing is left.
    const name = (i.member.nick || user.global_name || user.username).replace(/[^a-z\u00c0-\u017f]/gi, '').slice(0, 12);
    const file = path.join(waiting, user.id), again = fs.existsSync(file + '.json');
    const since = again ? read(file + '.json').since : Date.now();
    fs.mkdirSync(waiting, { recursive: true });
    fs.writeFileSync(file + '.png', Buffer.from(await answer.arrayBuffer()));
    fs.writeFileSync(file + '.json', JSON.stringify({
        since, name, country, sex: pick(['M', 'F']), mistakes: mistake == RANDOM ? [] : [mistake],
        line: pick(kind.hello), approved: pick(kind.approved), denied: pick(kind.denied),
    }, null, 1));
    const others = files(waiting).length - 1;
    log(`${user.username} is in the draw, with ${others} others`);
    await edit(i, { content: `${again ? 'Your passport is changed.' : 'You are in the draw!'} ${others ? `${others} other${others > 1 ? 's are' : ' is'} waiting too.` : ''} ${settings.people} people are picked at random each time. Until then you can use /passport again to change your passport.`, components: [] });
}

// ---- The draw ----

let settings;  // minutes: how long people can sign up before the first draw. people: how many are picked each time

// Picks some of the people who are waiting, when everybody from the last draw has been at the booth.
async function draw() {
    const all = files(waiting);
    if (!all.length || files(guests).filter(f => f != 'today.json').length || !today()) return;
    if (Date.now() - Math.min(...all.map(f => read(path.join(waiting, f)).since)) < settings.minutes * 60000) return;
    const picked = [];
    while (picked.length < settings.people && all.length) picked.push(all.splice(Math.floor(Math.random() * all.length), 1)[0].slice(0, -5));
    picked.forEach((user, n) => {
        // The picture first, and the form under another name until it is complete, because the game looks every second
        const from = path.join(waiting, user), to = path.join(guests, `${Date.now() + n}-${user}`);
        fs.copyFileSync(from + '.png', to + '.png');
        fs.copyFileSync(from + '.json', to + '.part');
        fs.renameSync(to + '.part', to + '.json');
        fs.rmSync(from + '.json');
        fs.rmSync(from + '.png');
    });
    log(`Picked ${picked.length} of ${picked.length + all.length}`);
    await tellAll(`🎲 Next at the border: ${picked.map(user => `<@${user}>`).join(', ')}${all.length ? ` (${all.length} still waiting)` : ''}`, picked);
}

// ---- /results: telling it in a channel ----

const channelFile = path.join(waiting, 'channel.txt');  // the number of the channel, if there is one
const WRITE = 1n << 10n | 1n << 11n;                    // the rights to see a channel and to write in it

function chooseChannel(i) {
    fs.rmSync(channelFile, { force: true });
    if (!i.data.options[0].value) return tell(i, 'I don\'t tell the results anymore.');
    const rights = BigInt(i.app_permissions);
    if (!(rights & 8n) && (rights & WRITE) != WRITE) return tell(i, 'I am not allowed to write here. Give me the rights View Channel and Send Messages in this channel, and use /results again.');
    fs.mkdirSync(waiting, { recursive: true });
    fs.writeFileSync(channelFile, i.channel_id);
    return tell(i, 'I will tell here who was picked and how it went.');
}

// Everybody who didn't come to the booth yet has to sign up again.
function reset(i) {
    const people = files(waiting).length + files(guests).filter(f => f != 'today.json').length;
    for (const dir of [guests, waiting].filter(fs.existsSync))
        for (const file of fs.readdirSync(dir))
            if (/\d\.(json|png|part)$/.test(file)) fs.rmSync(path.join(dir, file));
    log(`Reset: ${people} removed`);
    return tell(i, `Done, ${people} ${people == 1 ? 'person was' : 'people were'} removed. Everybody can use /passport again.`);
}

async function tellAll(content, users) {
    if (fs.existsSync(channelFile)) await call('POST', `/channels/${fs.readFileSync(channelFile, 'utf8')}/messages`, { content, allowed_mentions: { users } });
}

// People who left the booth. The game writes that down next to their form.
async function results() {
    const done = path.join(guests, 'done');
    for (const file of fs.existsSync(done) ? fs.readdirSync(done).filter(f => f.endsWith('.result')).sort() : []) {
        const where = path.join(done, file), user = file.match(/^\d+-(\d+)\.result$/)?.[1];
        if (user) {
            const { result, day } = read(where);
            const how = { approved: '✅ was let in', denied: '❌ was not let in', detained: '🚨 was detained' }[result] ?? 'went away without an answer';
            await tellAll(`<@${user}> ${how} on day ${day}.`, [user]);
            log(`${user}: ${result}`);
        }
        fs.rmSync(where);
    }
}

async function look() {
    let wait = 3;
    for (const job of [results, draw])
        try { await job(); }
        catch (e) {
            log(`Something went wrong, trying again in a minute: ${e.message}`);
            wait = 60;
        }
    setTimeout(look, wait * 1000);
}

async function handle(i) {
    if (!i.member) return;
    const moderator = (BigInt(i.member.permissions) & (MODERATOR | 8n)) != 0n;  // 8 = administrator
    if (i.type == 2 && i.data.name == 'passport') {
        const reason = closed(i.member.user.id);
        return reason ? tell(i, reason) : respond(i, 4, countryButtons(today()));
    }
    if (i.type == 3 && i.data.custom_id.startsWith('country:')) {
        const reason = closed(i.member.user.id);
        return reason ? respond(i, 7, { content: reason, components: [] }) : respond(i, 9, form(today(), i.data.custom_id.slice(8)));
    }
    if (i.type == 5 && i.data.custom_id.startsWith('form:')) return signUp(i);
    if (!moderator) return tell(i, 'Only moderators can do that.');
    if (i.type == 2 && i.data.name == 'reset') return reset(i);
    if (i.type == 2 && i.data.name == 'results') return chooseChannel(i);
}

// ---- The connection ----

let tries = 0, telling = false;
async function connect() {
    let number = null, heard = true, beat, over = false;
    const again = why => {
        if (over) return;
        over = true;
        clearInterval(beat);
        const wait = Math.min(60, 2 ** ++tries);
        log(`${why}, trying again in ${wait} s`);
        setTimeout(connect, wait * 1000);
    };
    let socket;
    try {
        const { url } = await (await fetch(api + '/gateway', { signal: AbortSignal.timeout(10000) })).json();
        socket = new WebSocket(url + '/?v=10&encoding=json');
    } catch (e) { return again(`Discord can't be reached (${e.message})`); }
    const send = (op, d) => socket.readyState == 1 && socket.send(JSON.stringify({ op, d }));
    const stop = why => { again(why); socket.close(); };
    socket.onerror = () => { };  // onclose comes after it
    socket.onclose = e => {
        if (e.code == 4004) { over = true; clearInterval(beat); setTimeout(start, 3000); return; }  // a wrong token: ask for a new one
        again(`Connection closed (${e.code})`);
    };
    socket.onmessage = async ({ data }) => {
        const { op, d, s, t } = JSON.parse(data);
        if (s) number = s;
        if (op == 10) {
            beat = setInterval(() => {
                if (!heard) return stop('Discord went quiet');
                heard = false;
                send(1, number);
            }, d.heartbeat_interval);
            send(2, { token, intents: 0, properties: { os: 'windows', browser: 'bot', device: 'bot' } });
        }
        if (op == 11) heard = true;
        if (op == 1) send(1, number);
        if (op == 7) stop('Discord asks to connect again');
        if (op == 9) stop('The session ended');
        if (t == 'READY') {
            tries = 0;
            app = d.application.id;
            try {
                await call('PUT', `/applications/${app}/commands`, commands);
                log(`${d.user.username} is online. People can use /passport, moderators /results and /reset`);
            } catch (e) { log(`The commands could not be added: ${e.message}`); }
            if (!telling) look();
            telling = true;
        }
        if (t == 'INTERACTION_CREATE')
            try { await handle(d); }
            catch (e) {
                log(`Something went wrong: ${e.message}`);
                const sorry = 'Something went wrong. Please try again later.';
                await tell(d, sorry).catch(() => edit(d, { content: sorry })).catch(() => { });
            }
    };
}

async function start() {
    settings = await setup.settings();
    guests = path.join(setup.plugin(settings.game), 'guests');
    token = await setup.findToken(api);
    log(`Guests go to ${guests}`);
    log('Keep this window open while you play');
    connect();
}
start();
