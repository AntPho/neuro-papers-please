# How the mod talks to the AI

What the AI receives, in which order, and when it can do what.

This describes version 0.2.5 with the default settings. The examples are copied from the logs of real test runs, most of them from day 19.

**New** and **Updated** mark what changed since version 0.2.4. There is a [short list](#what-changed-in-025) too.

- [What changed in 0.2.5](#what-changed-in-025)
- [One traveller, step by step](#one-traveller-step-by-step)
- [The whole message](#the-whole-message)
- [When the AI has to act](#when-the-ai-has-to-act)
- [When each action is available](#when-each-action-is-available)
- [When a choice is refused](#when-a-choice-is-refused)
- [Names of facts](#names-of-facts)
- [Outside the normal work](#outside-the-normal-work)
- [Giving feedback](#giving-feedback)

## What changed in 0.2.5

| Part | Change | |
|---|---|---|
| [Step 2](#one-traveller-step-by-step) | The AI is told what somebody puts on the counter, as soon as it lies there | **New** |
| [Step 4](#one-traveller-step-by-step) | A hint when the sex on the passport doesn't fit how the person looks | **New** |
| [Before a day](#outside-the-normal-work) | The text of the newspaper | **New** |
| [Bombings on days 6 and 12](#outside-the-normal-work) | The alarm, and what the bomber shouts | **New** |
| [Step 4](#one-traveller-step-by-step) | Papers open right away, also while the person is still talking | **Updated** |
| [Step 9](#one-traveller-step-by-step) | A citation says that it is about the person before, and no longer delays the next one | **Updated** |
| [`detain`](#when-each-action-is-available) | From day 9, the description says that it pays a bonus | **Updated** |

## Words used here

These are the messages of the [Neuro SDK](https://github.com/VedalAI/neuro-sdk) that the mod uses.

| Word | Message | Meaning |
|---|---|---|
| Info | `context`, silent | The AI should know this, but doesn't have to react. Almost everything is sent like this. |
| Poke | `context`, not silent | A short reminder that the AI can act now |
| Forced question | `actions/force` | The AI has to choose. Contains the whole situation again. |
| Available | `actions/register` | The AI can use this action from now on. `actions/unregister` takes it away. |

## One traveller, step by step

1. **Somebody comes.** Everything that is said arrives line by line, as info.
   ```
   A new person walks up to your booth.
   You: Papers, please.
   You: What is the purpose of your trip?
   Them: Visiting.
   ```
2. **They put something on the counter.** **New:** the AI is told right away what it is.
   ```
   They put EntryPermit, IdSupplement, Passport on the counter.
   ```
   Each document gets an action, such as `open_passport`.

   The same message comes for everything else that somebody puts down, at any time: money, notes, cards, tokens, and things that they hand back. What the machines in the booth print isn't in it.
3. **The whole message** comes once per person, and the other actions become available. See [below](#the-whole-message).
4. **The AI opens a paper** and gets its text. **Updated:** this happens right away, also while the person is still talking.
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
   **New:** if the sex on the passport doesn't fit how the person looks, that line says so. Nothing is added if it fits.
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
7. **The AI stamps.** `approve` or `deny` only places the stamp. The papers stay on the desk.
   ```
   ## You have stamped their papers
   - Passport: stamped DENIED, with a reason. It is still on your desk.
   If you are done, give everything back with return_documents.
   ```
8. **The AI gives the papers back** with `return_documents`, and the person leaves.
9. **A mistake** is printed as a citation. **Updated:** the message comes when it is out of the printer, and says that it is about the person before. The next person is called without waiting for it, so they can be there already.
   ```
   This is printed for you, about the person before: Citation. It says:
   - [Citation/Message] Protocol Violated. Applicant clear for entry
   - [Citation/Penalty] WARNING ISSUED - NO PENALTY
   ```

After the whole message, the AI mostly gets only what is new.

## The whole message

This is step 3, complete. The title of each part is a good name to use in feedback.

```
## What you remember of earlier visitors
- Day 19: Them: Thank you for yesterday. / Them: My aim is not like before.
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
- 3/4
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
- [Speech/Purpose] visit
- [Speech/Duration] 2 months
## On the counter, not opened yet
- EntryPermit
- IdSupplement
- Passport
You are the border inspector. Check the traveller's papers, then pick your next action.
```

- Parts that don't apply are left out. The wanted list (`Bulletin (page criminals)`), for example, starts on day 14.
- If the country isn't known yet, its rulebook page comes later.
- With `RepeatRules = false`, the AI only gets the parts and lines that are new.

## When the AI has to act

Once something new has been sent and the AI can act:

| Time | What happens |
|---|---|
| About 2 seconds | First poke: `[Choose your next action: approve, deny, open_passport, inspect, ...]` |
| About every 4 seconds after that | Another poke (`PokeSeconds`) |
| After 20 seconds without an action | Forced question (`ForceSeconds`) |
| Still no answer | The question is repeated twice, after about 1 minute and 40 seconds later. Then the mod stops asking. |

- The AI can act at any time. It doesn't have to wait for a poke.
- While the mod is busy on screen, for example stamping, the actions are taken away and the time doesn't count.
- `check_rulebook` is no answer to a question, so the waiting starts again after it.
- `compare_with`, attacks, the bomb and the evening are forced questions right away.
- With `FreeActions = false`, there are no pokes. Every question is forced right away.

## When each action is available

| Action | Available when |
|---|---|
| `open_...` | That paper is on the counter and not opened yet |
| `check_rulebook` | Before the first person of the day, and at most twice per person |
| `approve` | There is a passport to stamp, or the slip that replaces a confiscated one |
| `deny` | The same, also with a visa slip if there is no passport, and after an approval |
| `inspect` | At least two known things can be compared. Comparisons that say nothing are left out. |
| `compare_with` | Right after `inspect`, if more than one thing fits |
| `stamp_reason` | From day 18, until the reason is stamped. It is refused if no discrepancy was found yet. |
| `return_documents` | After stamping, or before it if the person asks for the papers |
| `fingerprint`, `search` | The game shows that button |
| `detain` | The game shows that button. **Updated:** from day 9, its description ends with `You will get bonus credits from guard for detaining.` The first visitor of that day is the guard who offers this. |
| `confiscate_passport` | The booth has the drawer (from day 24) and the game allows it for this passport |
| `return_item` | The person gave something that can be handed back |
| `give` | The person would take something that belongs to the AI |
| `poison_passport` | The AI has the poison, and there is a passport to stamp |
| `hang_up`, `take_down` | The AI has something that fits on the wall, or something hangs there |
| `shoot`, `hold_fire` | During an attack, if the AI has the key of a gun |
| `unscrew_bomb`, `cut_wires` | The bomb is in the booth |
| `end_day` | In the evening |

The list to pick from (the `enum` in the schema) only has what is possible at that moment. When it changes, the mod registers the action again.

## When a choice is refused

The answer to the action then has `success: false` and one of these messages. If the AI doesn't choose again within 8 seconds, it gets a forced question that starts with the reason.

| Situation | Message |
|---|---|
| The action isn't available | `That action isn't available right now.` |
| A value that isn't in the list | `'...' isn't possible. Pick one of: ...` |
| `stamp_reason` without a discrepancy | `The REASON FOR DENIAL stamp isn't there yet. Find the reason first: inspect what is wrong.` It also names the papers that are still closed. |
| `return_documents` after a denial without a reason, from day 18 | `The denial has no reason stamp yet, and that gets you a citation. ...` Only once: the second time it is accepted. |
| `approve` while the AI itself says that something is wrong | `You say that something is wrong. ...` At most twice. |
| `end_day` with too many bills | How much is too much. The third time, the mod pays in the given order until the money is gone. |

An accepted action gets `success: true` right away, before it is done on screen.

The mod never says whether a person should be let in. An `approve` that turns out wrong is accepted like any other.

## Names of facts

Everything that can be inspected has a name in brackets, made of the paper and the field: `[Passport/Name]`. These names are also what `inspect` and `compare_with` offer.

| Name | What it is |
|---|---|
| `Booth/Clock` | Today's date |
| `Booth/Face` | How the person looks, with height |
| `Booth/Weight` | The measured weight |
| `Booth/Counter` | The counter. Compared with a rule, it reports a missing paper. |
| `Speech/Purpose`, `Speech/Duration` | What the person said |
| `Rules/...` | A rule, or something on a rulebook page |
| `Bulletin/Criminal0` to `Criminal2` | The wanted criminals |
| `Passport/...`, `EntryPermit/...`, ... | A field on that paper |

Pictures are described in words. If there is only `(picture)`, the AI has to inspect it to find out more, for example with fingerprints.

## Outside the normal work

- **Before a day** (**New**): what is printed in the newspaper: `You read the newspaper before work. It says: ...`
- **Start of a day:** the date, the bulletin and the rulebook. If the rules changed, a list of what is new and what is gone. If the AI lost this day before, why.
- **The first time something can be inspected that day:** a short explanation of how `inspect` works.
- **Attack, bomb and evening:** one forced question with everything needed for it.
- **Bombings on days 6 and 12** (**New**): `ALARM: the border is under attack! You can only watch from your booth.` Then what the bomber shouts, such as `Somebody outside shouts: FOR KOLECHIA!`, and `There is an explosion!` There is nothing to choose.
- **After losing:** `You lost day 15, but you get another try. You go back to the start of day 15.`

## Giving feedback

The most useful things to send:

- the version of the mod, and which AI and server you used
- settings that you changed
- the day and the name of the traveller
- the part or step from this page
- `BepInEx\LogOutput.log`. It is replaced at the next start of the game, so copy it first.
