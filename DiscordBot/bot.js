// The Discord side of the guests: people sign up with /passport, a moderator lets them in with /guests,
// and then the character mod puts them in the queue of the game (NeuroCharacters/Guests.cs).
// When they leave the booth, the bot tells how it went in the channel where a moderator used /results.
// It needs Node 22 or newer and nothing else. Start it with start.bat. The first time, setup.js asks for what is missing.
// It only gets to see its own commands and forms, never what people write in the chat.
const fs = require('fs'), path = require('path');
const setup = require('./setup.js');
const kinds = require('./lines.js');

const api = process.env.DISCORD_API || 'https://discord.com/api/v10';
let guests;                                                                // the folder where the game looks for them
const waiting = process.env.WAITING_DIR || path.join(__dirname, 'waiting');  // who still needs a yes from a moderator
const countries = { Arstotzka: 'Arstotzka', Antegria: 'Antegria', Impor: 'Impor', Kolechia: 'Kolechia', Obristan: 'Obristan', Republia: 'Republia', UnitedFed: 'United Federation' };
const MODERATOR = 1n << 13n;  // the right to manage messages
const PRIVATE = 64;           // only the person who used the command sees the answer

const log = text => console.log(new Date().toTimeString().slice(0, 8), text);
const files = dir => fs.existsSync(dir) ? fs.readdirSync(dir).filter(f => f.endsWith('.json')).sort() : [];
const read = file => JSON.parse(fs.readFileSync(path.join(waiting, file), 'utf8'));
const plain = text => (text || '-').replace(/[\\*_~`|>#\[\]()<:@]/g, '\\$&');  // no bold text, links and such
const remove = id => ['.json', '.png'].forEach(end => fs.rmSync(path.join(waiting, id + end), { force: true }));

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
    { name: 'passport', description: 'Become a traveller in Papers, Please, with your profile picture', contexts: [0] },
    { name: 'guests', description: 'Look at the people who want to enter', contexts: [0], default_member_permissions: String(MODERATOR) },
    {
        name: 'results', description: 'Tell in this channel who was let in and who wasn\'t', contexts: [0], default_member_permissions: String(MODERATOR),
        options: [{ type: 5, name: 'on', description: 'False = stop telling it', required: true }],
    },
];

// ---- /passport: the form ----

// Everything is filled in already, so pressing the button is enough.
const RANDOM = 'random';
const label = (label, description, component) => ({ type: 18, label, description, component });
function form(member) {
    // Their name on this server, without the signs that don't fit in a passport
    const name = (member.nick || member.user.global_name || member.user.username).replace(/[^a-z\u00c0-\u017f' ]/gi, '').replace(/ +/g, ' ').trim().slice(0, 25).trim();
    return {
        custom_id: 'form', title: 'Your passport',
        components: [
            label('Name', 'First and last name, up to 12 letters each. Everybody will see it.', { type: 4, custom_id: 'name', style: 1, max_length: 25, value: name || undefined, placeholder: 'Gary Soup' }),
            label('Country', undefined, { type: 3, custom_id: 'country', options: [{ value: RANDOM, label: 'Surprise me', default: true }, ...Object.entries(countries).map(([value, label]) => ({ value, label }))] }),
            label('What kind of traveller are you?', 'This decides what you say at the booth, and when you hear the answer.',
                { type: 21, custom_id: 'kind', options: Object.entries(kinds).map(([value, k], i) => ({ value, label: k.label, description: k.about, default: i == 0 })) }),
            label('Your own first words', 'If you like. Without this you say something that fits.', { type: 4, custom_id: 'line', style: 1, max_length: 70, required: false, placeholder: 'I am here to sell illegal soup.' }),
            label('What is wrong with your papers?', 'The game uses one of the boxes you tick. Nothing ticked is a surprise. Nobody gets told!',
                { type: 22, custom_id: 'mistakes', required: false, min_values: 0, options: Object.entries(mistakes).map(([value, [label, description]]) => ({ value, label, description })) }),
        ],
    };
}
// The names are the same as in NeuroCharacters/Guests.cs
const mistakes = {
    honest: ['Nothing, I am honest'],
    name: ['The name is different on one paper'],
    photo: ['The photo is somebody else'],
    expired: ['Something is expired'],
    missing: ['I forgot a paper'],
    number: ['The passport number is different on one paper', 'Not for people from Arstotzka'],
    story: ['I say something else than my papers', 'Not for people from Arstotzka'],
    hide: ['I hide something under my clothes', 'From day 7 for people from Arstotzka, from day 13 for everybody'],
    seal: ['There is a fake seal on it', 'From day 11, not for people from Arstotzka'],
};
const pick = list => list[Math.floor(Math.random() * list.length)];

// Why somebody can't sign up now, or nothing.
function busy(user) {
    if (files(waiting).some(f => read(f).user == user)) return 'You already signed up. A moderator still has to look at it.';
    if (files(guests).some(f => f.endsWith(`-${user}.json`))) return 'You are already in the queue. Wait until you were at the booth.';
}

async function signUp(i) {
    const user = i.member.user;
    await respond(i, 5, { flags: PRIVATE });  // "thinking": Discord wants an answer within 3 seconds, and the picture can take longer
    const reason = busy(user.id);
    if (reason) return edit(i, { content: reason });
    const values = Object.fromEntries(i.data.components.map(c => c.component).filter(Boolean).map(c => [c.custom_id, c.type == 3 ? c.values[0] : c.values ?? c.value]));
    const readable = /[a-z\u00c0-\u017f]/i;  // the letters that the game has for everybody
    const own = values.line?.trim(), kind = kinds[values.kind] ?? kinds.polite;
    if (!readable.test(values.name) || own && !readable.test(own)) return edit(i, { content: 'Your name and your own words need normal letters (A to Z). Use /passport to try again.' });
    const wrong = (values.mistakes ?? []).filter(m => mistakes[m]);
    // A surprise country is one where what they ticked is possible
    const home = wrong.includes('hide'), abroad = wrong.some(m => ['number', 'story', 'seal'].includes(m));
    const country = countries[values.country] ? values.country : home && !abroad ? 'Arstotzka' : pick(Object.keys(countries).filter(c => c != 'Arstotzka' || !abroad));

    // Their picture on this server, or else their own, or else the one Discord gives to everybody without a picture
    const cdn = process.env.DISCORD_CDN || 'https://cdn.discordapp.com';
    const picture = i.member.avatar ? `${cdn}/guilds/${i.guild_id}/users/${user.id}/avatars/${i.member.avatar}.png?size=512`
        : user.avatar ? `${cdn}/avatars/${user.id}/${user.avatar}.png?size=512` : `${cdn}/embed/avatars/${(BigInt(user.id) >> 22n) % 6n}.png`;
    const answer = await fetch(picture, { signal: AbortSignal.timeout(10000) });
    if (!answer.ok) throw new Error(`no picture: ${answer.status}`);

    const id = `${Date.now()}-${user.id}`;  // the time first, so the oldest one is first
    fs.mkdirSync(waiting, { recursive: true });
    fs.writeFileSync(path.join(waiting, id + '.png'), Buffer.from(await answer.arrayBuffer()));
    fs.writeFileSync(path.join(waiting, id + '.json'), JSON.stringify({
        user: user.id, username: user.username, picture, name: values.name, country, sex: pick(['M', 'F']), mistakes: wrong, line: own || pick(kind.hello), approved: pick(kind.approved), denied: pick(kind.denied),
    }, null, 1));
    log(`${user.username} signed up as ${values.name}`);
    await edit(i, { content: 'Thank you! If a moderator says yes, you will walk up to the booth soon. Don\'t tell anybody what is wrong with your papers!' });
}

// ---- /guests: a moderator says yes or no ----

// The first person who is waiting, with buttons. above = what happened to the one before.
function next(above = '') {
    const all = files(waiting);
    if (!all.length) return { content: `${above}\nNobody is waiting.`.trim(), embeds: [], components: [] };
    const id = all[0].slice(0, -5), g = read(all[0]);
    return {
        content: `${above}\n${all.length} waiting. Look at the picture and at every line: it all ends up in the game.`.trim(),
        embeds: [{
            title: plain(g.name), description: `from ${countries[g.country]}, signed up by <@${g.user}> (${plain(g.username)})`, image: { url: g.picture },
            fields: [{ name: 'First words', value: plain(g.line) }, { name: 'Let in', value: plain(g.approved) }, { name: 'Not let in', value: plain(g.denied) }],
        }],
        components: [{ type: 1, components: [
            { type: 2, style: 3, label: 'Let them in the queue', custom_id: 'yes:' + id },
            { type: 2, style: 4, label: 'Reject', custom_id: 'no:' + id },
        ] }],
    };
}

async function decide(i) {
    const [answer, id] = i.data.custom_id.split(':');
    if (!/^\d+-\d+$/.test(id)) return;
    if (!files(waiting).includes(id + '.json')) return respond(i, 7, next('Somebody else already decided about that one.'));
    const g = read(id + '.json');
    if (answer == 'yes') {
        // The picture first, and the form under another name until it is complete, because the game looks every second
        fs.mkdirSync(guests, { recursive: true });
        fs.copyFileSync(path.join(waiting, id + '.png'), path.join(guests, id + '.png'));
        const { name, country, line, approved, denied, sex, mistakes } = g;
        fs.writeFileSync(path.join(guests, id + '.part'), JSON.stringify({ name, country, line, approved, denied, sex, mistakes }));
        fs.renameSync(path.join(guests, id + '.part'), path.join(guests, id + '.json'));
    }
    remove(id);
    log(`${i.member.user.username} said ${answer} to ${g.name} (${g.username})`);
    await respond(i, 7, next(answer == 'yes' ? '✅ The last one is in the queue.' : '❌ The last one was rejected.'));
}

// ---- /results: how it went ----

const channelFile = path.join(waiting, 'channel.txt');  // the number of the channel, if there is one
const WRITE = 1n << 10n | 1n << 11n;                    // the rights to see a channel and to write in it

function chooseChannel(i) {
    fs.rmSync(channelFile, { force: true });
    if (!i.data.options[0].value) return tell(i, 'I don\'t tell the results anymore.');
    const rights = BigInt(i.app_permissions);
    if (!(rights & 8n) && (rights & WRITE) != WRITE) return tell(i, 'I am not allowed to write here. Give me the rights View Channel and Send Messages in this channel, and use /results again.');
    fs.mkdirSync(waiting, { recursive: true });
    fs.writeFileSync(channelFile, i.channel_id);
    return tell(i, 'I will tell here how it went for everybody who signed up.');
}

// Looks every few seconds for people who left the booth. The game writes that down next to their form.
async function tellResults() {
    const done = path.join(guests, 'done');
    let wait = 3;
    try {
        for (const file of fs.existsSync(done) ? fs.readdirSync(done).filter(f => f.endsWith('.result')).sort() : []) {
            const where = path.join(done, file), user = file.match(/^\d+-(\d+)\.result$/)?.[1];
            if (user && fs.existsSync(channelFile)) {
                const { result, day } = JSON.parse(fs.readFileSync(where, 'utf8'));
                const { name } = JSON.parse(fs.readFileSync(where.replace(/result$/, 'json'), 'utf8'));
                const how = { approved: '✅ was let in', denied: '❌ was not let in', detained: '🚨 was detained' }[result] ?? 'went away without an answer';
                await call('POST', `/channels/${fs.readFileSync(channelFile, 'utf8')}/messages`, { content: `<@${user}> **${plain(name)}** ${how} on day ${day}.`, allowed_mentions: { users: [user] } });
                log(`${name}: ${result}`);
            }
            fs.rmSync(where);
        }
    } catch (e) {
        log(`The results could not be told, trying again in a minute: ${e.message}`);
        wait = 60;
    }
    setTimeout(tellResults, wait * 1000);
}

async function handle(i) {
    if (!i.member) return;
    const moderator = (BigInt(i.member.permissions) & (MODERATOR | 8n)) != 0n;  // 8 = administrator
    if (i.type == 2 && i.data.name == 'passport') {
        const reason = busy(i.member.user.id);
        return reason ? tell(i, reason) : respond(i, 9, form(i.member));
    }
    if (i.type == 5 && i.data.custom_id == 'form') return signUp(i);
    if (!moderator) return tell(i, 'Only moderators can do that.');
    if (i.type == 2 && i.data.name == 'guests') return respond(i, 4, { ...next(), flags: PRIVATE });
    if (i.type == 2 && i.data.name == 'results') return chooseChannel(i);
    if (i.type == 3) return decide(i);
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
                log(`${d.user.username} is online. People can use /passport, moderators /guests and /results`);
            } catch (e) { log(`The commands could not be added: ${e.message}`); }
            if (!telling) tellResults();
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
    guests = path.join(setup.plugin(await setup.findGame()), 'guests');
    token = await setup.findToken(api);
    log(`Guests go to ${guests}`);
    log('Keep this window open while you play');
    connect();
}
start();
