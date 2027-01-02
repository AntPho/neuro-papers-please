# How the mod talks to the AI

What the AI receives, in which order, and when it can do what.

This describes version 0.3.0 with the default settings. The examples are copied from the logs of real test runs, most of them from day 19.

**New** and **Updated** mark what changed since version 0.2.11. There is a [short list](#what-changed-in-0212) too. Version 0.3.0 talks the same way as 0.2.12.

- [What changed in 0.2.12](#what-changed-in-0212)
- [Words used here](#words-used-here)
- [Calling people](#calling-people)
- [One traveller, step by step](#one-traveller-step-by-step)
- [Names of people](#names-of-people)
- [The whole message](#the-whole-message)
- [When the AI has to act](#when-the-ai-has-to-act)
- [When each action is available](#when-each-action-is-available)
- [When a choice is refused](#when-a-choice-is-refused)
- [Names of facts](#names-of-facts)
- [Outside the normal work](#outside-the-normal-work)
- [When the connection is lost](#when-the-connection-is-lost)
- [Giving feedback](#giving-feedback)

## What changed in 0.2.12

| Part | Change | |
|---|---|---|
| [Connection](#when-the-connection-is-lost) | The mod connects again by itself, and tells the AI everything about the current person again | **New** |
| [`reread_document`](#when-each-action-is-available) | At most three times per person. The description says so | **Updated** |
| [Transcript](#the-whole-message) | The person's own words. It gave the exact meaning before, such as `1 month` for "a few weeks" | **Updated** |
| [Text of the papers](#the-whole-message) | No page numbers, no internal name for plaques, `United Federation` in one line, and one heading per paper | **Updated** |
| [Calling people](#calling-people) | On days 12 and 29, the start of the day comes before the official who is already waiting | **Updated** |
| [Stamping](#one-traveller-step-by-step) | After a second stamp, the missing reason stamp and `return_documents` are mentioned again | **Updated** |
| [Clock of the shift](#the-clock-of-the-shift) | The slower clock after losing because of money is remembered when the game is closed | **Updated** |

## Words used here

These are the messages of the [Neuro SDK](https://github.com/VedalAI/neuro-sdk) that the mod uses.

| Word | Message | Meaning |
|---|---|---|
| Info | `context`, silent | The AI should know this, but doesn't have to react. Most messages are sent like this. |
| Loud info | `context`, not silent | The AI should know this, and it is its turn. Used for the whole message, for the part `You have stamped their papers`, and for the result of an inspection where everything matches. Also when the AI can call somebody, and for the text of `reread_document`. `On the counter, not opened yet` is only loud the first time for each person. |
| Poke | `context`, not silent | A short reminder that the AI can act now |
| Forced question | `actions/force` | The AI has to choose. Contains the whole situation again. |
| Available | `actions/register` | The AI can use this action from now on. `actions/unregister` takes it away. |

## Calling people

Nobody comes before the AI calls them. Both messages are loud info.

- **In the morning,** after the bulletin and the rulebook, the AI gets `start_day`:
  ```
  You are ready to open your booth. Nobody comes before you use start_day.
  ```
  The working time only starts then, so it loses nothing by waiting. If an official comes first, such as the boss on day 10, he comes by himself, and `start_day` follows after him.
- **When somebody has left,** it gets `call_next_traveller`:
  ```
  Your booth is empty. Call the next person with call_next_traveller.
  ```
  The clock goes on while nobody is there. The description of the action says so.
- **If the AI doesn't call anybody,** it gets pokes, and a forced question after 20 seconds. If there is no answer to that for 20 seconds, the mod calls the person.
- An attack, or the end of the day, takes these actions away.
- With `FreeActions = false`, the mod still calls everybody itself. That saves one AI request per person.

## One traveller, step by step

1. **Somebody comes.** Everything that is said arrives line by line, as info. At first the AI doesn't know who it is, so the person is called `Them`. See [Names of people](#names-of-people).
   ```
   A new person walks up to your booth.
   You: Papers, please.
   You: What is the purpose of your trip?
   Them: Visiting.
   ```
2. **They put something on the counter.** The AI is told right away what it is.
   ```
   They put EntryPermit, IdSupplement, Passport on the counter.
   ```
   Each document gets an action, such as `open_passport`. The list of what isn't opened yet follows as loud info when the conversation starts, so the AI can open something right away:
   ```
   ## On the counter, not opened yet
   - EntryPermit
   - IdSupplement
   - Passport
   ```
   Only this first list is loud. When it changes later, the new one comes as silent info. If nobody says anything, there is no separate list, because the whole message follows right away.

   `They put ... on the counter.` also comes for everything else that somebody puts down, at any time: money, notes, cards, tokens, and things that they hand back. What the machines in the booth print isn't in it.
3. **The whole message** comes once per person, and the other actions become available. It is loud info. There are no pokes between the first list and this message, so the AI has time to react to each of them. See [below](#the-whole-message).
4. **The AI opens a paper** and gets its text. This happens right away, also while the person is still talking.
   ```
   You look at Passport. It says:
   - [Passport/Country] Impor
   - [Passport/Name] Baehlerov, Alan
   - [Passport/Face] (photo, it shows the same face as the person in front of you)
   - [Passport/BirthDate] 1940.06.11
   - [Passport/Gender] M
   - [Passport/IssuingCity] Enkyo
   - [Passport/ExpirationDate] 1984.07.23
   - [Passport/IdNumber] H7WL2-PH28P
   ```
   If the sex on the passport doesn't fit how the person looks, that line says so. Nothing is added if it fits.
   ```
   - [Passport/Gender] F (this doesn't look right, the person in front of you looks like a man)
   ```
   This only compares what a player can see too. Some people only look different, so it doesn't always mean that the passport is wrong.
5. **The AI inspects something.** `inspect` picks the first thing. Then `compare_with` offers only what fits the first pick, as a forced question:
   ```
   You highlighted:
   - [Booth/Face] the traveller looks like a woman, about 174 cm tall on the wall chart. You notice: Short Wavy Hair
   You can compare it with:
   - [Passport/Face] (photo, it shows the same face as the person in front of you)
   - [Passport/Gender] F
   ```
   If only one thing fits, there is no second question and it is compared right away.
6. **The result.** The AI gets the parts it compared again, and the list of its inspections.
   ```
   ## Your inspections of this traveller so far
   - Passport/Country vs Rules/RuleNoImpor: DISCREPANCY. The traveller was questioned about it.
   ```
   If two things contradict each other, the person is questioned first, and this message is silent. The AI is poked about 2 seconds later.

   If everything matches, it is loud info.
   ```
   - Booth/Face vs Passport/Face: matching.
   ```
7. **The AI stamps.** `approve` or `deny` only places the stamp. The papers stay on the desk. This message is loud info.
   ```
   ## You have stamped their papers
   - Passport: stamped DENIED, with a reason. It is still on your desk.
   If you are done, give everything back with return_documents.
   ```
   **Updated:** After every new stamp, for example when the AI changes APPROVED to DENIED, it gets this message completely again.

   From day 18, a denial without a reason stamp adds this line: `There is no REASON FOR DENIAL stamp on it.` If the AI has already found a discrepancy, it is this one: `The REASON FOR DENIAL stamp is available now.`
8. **The AI gives the papers back** with `return_documents`, and the person leaves.

   After `detain`, the guards come instead. When they take the person out of the booth, the AI gets this as info. The guard usually shouts first, but not always:
   ```
   Guard: OUT!
   Traveller was detained.
   ```
9. **A mistake** is printed as a citation. The message comes when it is out of the printer, and says that it is about the person before. The next person is called without waiting for it, so they can be there already.
   ```
   This is printed for you, about the person before: Citation. It says:
   - [Citation/Message] Protocol Violated. Applicant clear for entry
   - [Citation/Penalty] WARNING ISSUED - NO PENALTY
   ```

After the whole message, the AI mostly gets only what is new.

## Names of people

The AI sees a name as soon as a player would know it too. Until then, the person has a general name.

| Who | Before the AI knows them | After that |
|---|---|---|
| Ordinary travellers | `Them` | The name on their passport, once the AI has read it: `Alan Baehlerov` |
| Calensk, from day 9 | `Military Person` | `Calensk (guard)`, or `Vedal (guard)` with the custom characters |
| Sergiu, from day 17 | `Military Person` | `Sergiu (guard)` |
| The boss, from day 10 | `Official` | `Your Boss` |
| The investigator, from day 12 | `Official` | `Vonel (investigator)` |
| The messenger of Ezic | `Them` | `Ezic Agent`, from the second visit |

Somebody the AI already knows is announced by name: `Sergiu (guard) walks up to your booth.`

## The whole message

This is step 3, complete. The title of each part is a good name to use in feedback.

```
## What you remember of earlier visitors
- Day 19: Sergiu (guard): Thank you for yesterday. / My aim is not like before.
## Rules in effect today
- [Rules/RuleNeedPassport] Entrant must have a passport
- [Rules/RuleNeedCurrentDocs] All documents must be current
- [Rules/RuleNeedIdCard] Citizens must have an id card
- [Rules/RuleNeedEntryPermit] Foreigners require an entry permit
- [Rules/RuleNeedWorkPermit] Workers must have a work pass
- [Rules/RuleNoContraband] No weapons or contraband
- [Rules/RuleNeedDiplomaticAuth] Diplomats require authorization
- [Rules/RuleNeedIdSupplement] Foreigners require an id supplement
- [Rules/RuleNoImpor] No entry from Impor
## Booth
- [Booth/Clock] today's date: 1982.12.11
- [Booth/Weight] the traveller's measured weight: 76kg
- [Booth/Face] the traveller looks like a man, about 173 cm tall on the wall chart. You notice: Cropped Hair, Good Vision
- [Booth/Counter] the counter; compare it with a rule or document entry to report a missing document
## Bulletin (page criminals)
- [Bulletin/Criminal0] (picture)
- [Bulletin/Criminal1] (picture)
- [Bulletin/Criminal2] (picture)
## Rules (page region-im)
- IMPOR
- [Rules/DiploSealsImpor] (picture)
- [Rules/Impor-Passport0] (picture)
- [Rules/Impor-IssuingCities] Enkyo Haihan Tsunkeido
- [Rules/IssuingCity] Passport ISS. field must be valid
## Passport
- country on the cover: Impor
- has room for your visa stamp
## Transcript (what was said in the booth)
- [Speech/Purpose] Visiting.
- [Speech/Duration] It will be two months.
## On the counter, not opened yet
- EntryPermit
- IdSupplement
- Passport
You are the border inspector. Check the traveller's papers, then pick your next action.
```

- Parts that don't apply are left out. The wanted list (`Bulletin (page criminals)`), for example, starts on day 14.
- If the country isn't known yet, its rulebook page comes later.
- **Updated:** Page numbers such as `3/4` are left out. A paper has one heading, also when the mod adds something about it, such as `has room for your visa stamp`. The boss's plaques are read once, and not repeated for every person. A passport in the confiscation drawer can't be inspected, so its lines have no names in brackets: `- BirthDate: 1946.12.20`.
- **Updated:** `Transcript` has the person's own words, as the machine in the booth prints them. Some answers are vague, such as `I stay a few weeks.` The AI can inspect `Speech/Duration` to find out whether it fits the papers. If the person corrects an answer, the new one is added as `Traveler/Purpose` or `Traveler/Duration`.
- From day 24, `Rules in effect today` starts with the rule about confiscating passports. The words are from the rulebook, where it has a page of its own. From day 28 it is about all Arstotzkan passports:
  ```
  - CONFISCATE ARSTOTZKAN PASSPORTS BELONGING TO ALTAN RESIDENTS. Use confiscate_passport for that, before you detain them or give the papers back.
  ```
- With `RepeatRules = false`, the AI only gets the parts and lines that are new.

## When the AI has to act

Once something new has been sent and the AI can act:

| Time | What happens |
|---|---|
| About 2 seconds, or 5 to 7 seconds after loud info | First poke: `[Choose your next action: approve, deny, open_passport, inspect, ...]` |
| 10 to 14 seconds after a poke without an action | Another poke, twice as long as `PokeSeconds` (6 by default) |
| After 20 seconds without an action | Forced question (`ForceSeconds`) |
| Still no answer | Two reminders as loud info, `You haven't answered yet. ...`, after about 1 minute and 40 seconds later. Then the mod stops asking. The question to call somebody is not repeated, see [Calling people](#calling-people). |

- The AI can act at any time. It doesn't have to wait for a poke.
- **Between two people,** and before the booth opens, the first poke comes after 10 to 14 seconds too, so there is time to talk.
- Every message that isn't silent restarts the time until the next poke, so the AI gets the time to react to it. Once the AI has acted, that wait is over.
- `PokeSeconds` is saved in `NeuroPapers.cfg`. If you had version 0.2.5 or older, the old value (4) stays until you change it.
- While the first conversation with a person is going on, there are no pokes. The whole message comes right after it.
- While the mod is busy on screen, for example stamping, the actions are taken away and the time doesn't count.
- `check_rulebook` is no answer to a question, so the waiting starts again after it.
- `compare_with`, attacks, the bomb and the evening are forced questions right away.
- With `FreeActions = false`, there are no pokes. Every question is forced right away.

### The clock of the shift

The working day lasts only a few minutes, and talking takes time. So while the AI could do something but doesn't, the clock on the desk slows down:

| Time without an action | Clock |
|---|---|
| 0 to 8 seconds | Normal |
| 8 to 15 seconds | 2 times slower |
| 15 to 20 seconds | 3 times slower |
| More than 20 seconds | 4 times slower |

- After a game over because of money (in debt, or the family died), the clock is also 10% slower all the time, so the AI can earn more. Every further one adds 10%, up to 30%. It ends when the AI gets past the day it lost, or in a new game. **Updated:** it is remembered when the game is closed.
- As soon as the AI acts, this slowdown ends. An action that is refused counts too. A new question, for example after new papers, also starts at 0.
- Only this clock slows down. People, voices and attacks keep their speed, and it is always normal during an attack or with a bomb.
- It doesn't count while the mod is busy on screen.
- The AI isn't told about it.
- The times follow `ForceSeconds`. `SlowShift = false` turns it off.

### One forced question at a time

The Neuro SDK can only handle one `actions/force` at a time, so the mod never sends a second one while another is open.

- A question is done when one of its actions gets `success: true`. After `success: false` it stays open, because Neuro repeats it by herself.
- **If something new needs an answer meanwhile,** such as an attack, its actions are available right away. The situation is sent as loud info, and the forced question follows when the old one is done.
- **If the AI still answers the old question,** it gets `success: true` with `Too late, that isn't possible any more.`
- **If all actions of the old question were taken away,** the mod can't see when Neuro drops it. So it waits up to 20 seconds, and then sends the new one.

## When each action is available

| Action | Available when |
|---|---|
| `start_day` | In the morning, after the bulletin and the rulebook |
| `call_next_traveller` | The booth is empty, and the day isn't over |
| `open_...` | That paper is on the counter and not opened yet |
| `reread_document` | A paper of this person lies open on the desk, also after stamping. **Updated:** at most three times per person, so the AI can't keep doing this all day. The mod lifts the paper for a moment, and the AI gets the text of the pages that it has seen. Not with `FreeActions = false`, because every question has the text in it then. |
| `check_rulebook` | Before the first person of the day, and at most twice per person |
| `approve` | There is a passport to stamp, or the slip that replaces a confiscated one, or a visa slip, if there is no passport. That slip is described as `for denials only`, like it is printed on it. |
| `deny` | The same, and after an approval |
| `inspect` | At least two known things can be compared. Comparisons that say nothing are left out. |
| `compare_with` | Right after `inspect`, if more than one thing fits |
| `stamp_reason` | From day 18, until the reason is stamped. It is refused if no discrepancy was found yet. |
| `return_documents` | After stamping, or before it if the person asks for the papers |
| `fingerprint`, `search` | The game shows that button. The description of `fingerprint` ends with `Use to verify identity to clarify discovered discrepancy.` The one of `search` ends with `Used to clarify discrepancy.` |
| `detain` | The game shows that button. From day 9, its description ends with `You will get bonus credits from guard for detaining.` The first visitor of that day is the guard who offers this. |
| `confiscate_passport` | The booth has the drawer (from day 24) and the game allows it for this passport |
| `return_item` | The person gave something that can be handed back |
| `give` | The person would take something that belongs to the AI |
| `poison_passport` | The AI has the poison, and there is a passport to stamp |
| `hang_up`, `take_down` | The AI has something that fits on the wall, or something hangs there. `take_down` is also there while the boss is on his way. If the shutter is down, the mod opens it first, because the wall is behind it. |
| `shoot`, `hold_fire` | During an attack, if the AI has the key of a gun |
| `unscrew_bomb`, `cut_wires` | The bomb is in the booth |
| `end_day` | In the evening |

The list to pick from (the `enum` in the schema) only has what is possible at that moment. When it changes, the mod registers the action again.

## When a choice is refused

The answer to the action then has `success: false` and one of these messages. If the AI doesn't choose again within 8 seconds, it gets a forced question that starts with the reason. If a forced question is still open, it gets a poke instead.

| Situation | Message |
|---|---|
| The action isn't available | `That action isn't available right now.` |
| A value that isn't in the list | `'...' isn't possible. Pick one of: ...` |
| `stamp_reason` without a discrepancy | `The REASON FOR DENIAL stamp isn't there yet. Find the reason first: inspect what is wrong.` It also names the papers that are still closed. |
| `return_documents` after a denial without a reason, from day 18 | `The denial has no reason stamp yet, and that gets you a citation. ...` Only once: the second time it is accepted. Only if something is really wrong with this person. Otherwise the first try is accepted, because there is no reason to find. |
| `approve` while the AI itself says that something is wrong | `You say that something is wrong. ...` At most twice. |
| `end_day` with too many bills | How much is too much. The third time, the mod pays in the given order until the money is gone. |

An accepted action gets `success: true` right away, before it is done on screen.

The mod never says whether a person should be let in. An `approve` that turns out wrong is accepted like any other. The warning about the reason stamp does show that there is something to find, but only after a denial, and that can't be undone.

## Names of facts

Everything that can be inspected has a name in brackets, made of the paper and the field: `[Passport/Name]`. These names are also what `inspect` and `compare_with` offer.

| Name | What it is |
|---|---|
| `Booth/Clock` | Today's date |
| `Booth/Face` | How the person looks, with height |
| `Booth/Weight` | The measured weight |
| `Booth/Counter` | The counter. Compared with a rule, it reports a missing paper. |
| `Speech/Purpose`, `Speech/Duration` | What the person said, in their own words |
| `Traveler/Purpose`, `Traveler/Duration` | Their new answer, if they corrected it |
| `Rules/...` | A rule, or something on a rulebook page |
| `Bulletin/Criminal0` to `Criminal2` | The wanted criminals |
| `Passport/...`, `EntryPermit/...`, ... | A field on that paper |

Pictures are described in words. If there is only `(picture)`, the AI has to inspect it to find out more.

Fingerprints are compared with the other papers in words, as soon as the AI has seen both. It is about what a player can see, like with photos and seals. The AI still has to inspect them to report a difference.
```
- [Fingerprints/Fingerprints] (picture, the same as IdentityRecord/Fingerprints, different from AsylumGrant/Fingerprints)
- [IdentityRecord/Fingerprints] (picture, the same as the fingerprints you took)
- [IdSupplement/Thumbprint] (picture, different from the thumb of the fingerprints you took)
```

## Outside the normal work

- **Before a day:** what is printed in the newspaper: `You read the newspaper before work. It says: ...`
- **Start of a day:** the date, the bulletin and the rulebook. If the rules changed, a list of what is new and what is gone. If the AI lost this day before, why.
- **The first time something can be inspected that day:** a short explanation of how `inspect` works.
- **Attack, bomb and evening:** one forced question with everything needed for it. If another one is still open, see [above](#one-forced-question-at-a-time).
- **Bombings on days 6 and 12:** `ALARM: the border is under attack! You can only watch from your booth.` Then what the bomber shouts, such as `Somebody outside shouts: FOR KOLECHIA!`, and `There is an explosion!` There is nothing to choose.
- **The boss on days 10, 20 and 30:** `You see your boss coming towards the booth.` On day 10 it says `an official`, because the AI hasn't met him yet. If something of its own hangs on the wall, this follows: `On your wall: SonDrawing. You can still take things off with take_down before he is here.` The AI is poked, but doesn't have to do it. It isn't told that he only wants his plaques there.
- **The Ezic code:** the mod does this by itself. Once the AI has seen both Ezic papers, the sheet of letters and the card with holes (from day 10), the mod lays them on each other as soon as the booth is empty. That happens once. The AI gets the names as info, one after the other:
  ```
  You lay EzicHoles on EzicGrid, with the dots on top of each other. Through the holes you read: MIKHAIL* SARATOV
  You move it to the other dots. Now you read: STEPHENI GRAIRE*
  ```
  It remembers them. When it reads such a name on somebody's papers, it gets this: `You remember this name: Mikhail Saratov was in the EZIC code.`
- **After losing:** `You lost day 15, but you get another try. You go back to the start of day 15.`

## When the connection is lost

**New.** The mod used to connect only once, when the game started. Now it tries again every 3 seconds, also when the server is started after the game.

- While there is no server, the player has control. The game isn't paused.
- When the server is back, the mod says hello with `startup` and registers the actions again. A server that was restarted remembers nothing, so the AI gets [the whole message](#the-whole-message) about the person at the booth again, with the rules and every paper it had opened.
- A question that was open is asked again. An answer that was on its way is lost.

## Giving feedback

The most useful things to send:

- the version of the mod, and which AI and server you used
- settings that you changed
- the day and the name of the traveller
- the part or step from this page
- `BepInEx\LogOutput.log`. It is replaced at the next start of the game, so copy it first.
