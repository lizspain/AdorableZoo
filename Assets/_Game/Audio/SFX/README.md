# Animal SFX — Cartoon Sound Replacement Pass

Context for whoever (human or Claude Code) wires these into `AnimalDefinition` assets next. Read this before touching `petSfx`/`playSfx`/`feedSfx`/`celebrationSfx` on anything under `Assets/_Game/Data`.

## Why this folder exists

The Audio Content Pass logged in `Concept/My_Rainbow_Zoo_Execution_Plan.md` (2026-08-24) wired real-animal recordings from `Assets/cplomedia/Animals` onto 35 of the 77 `AnimalDefinition` roster entries (same-family substitutions, e.g. Wolf/Fox → Dog), and left 41 entries completely silent because no defensible match existed in that pack. Liz flagged that the real recordings generally **don't fit the game's tone** — per the design doc, audio here should be "a delightful bonus layer," light and chime-like, never harsh or realistic. This folder is the first-party replacement: cartoon-styled clips instead of straight field recordings, living under `Assets/_Game/Audio/SFX/Animals/<Animal>/` rather than the vendor `cplomedia` pack.

## The 4-slot convention (read this before wiring anything)

Every `AnimalDefinition` has exactly four SFX fields: `petSfx`, `playSfx`, `feedSfx`, `celebrationSfx`. Per the rule already established in the 2026-08-24 pass:

- `petSfx`, `playSfx`, and `feedSfx` **may share one clip** — call it the animal's **Base** sound.
- `celebrationSfx` **must always be a different clip** — call it the animal's **Joyful** sound. Pet/Play/Feed and Celebration can fire back-to-back in one interaction; a duplicate-sounding pair was the actual Phase 7 audio bug. Never let Base and Joyful be the same file.

Where a per-slot distinction is available (as with Cat below), prefer it — but Base-shared-3-ways + distinct Joyful is the documented minimum bar, not a corner being cut.

## A/B (and multi-entry) variants share one sound set

Several species have more than one `AnimalDefinition` roster entry — e.g. `AnimalDefinition_BearA` / `AnimalDefinition_BearB`, or Possum's two separate entries (the original placeholder plus the roster-generated one). These are the **same species in different visual skins/colors**, not different sounds. Wire every variant of a species to the **identical** Base/Joyful clips — don't source or duplicate per-variant audio.

## Status: Cat — DONE

`Assets/_Game/Audio/SFX/Animals/Cat/` now has 5 cartoon-synthesized clips (procedurally generated, not recordings — formant-shaped vocalizations tuned to the game's soft/cute tone):

| Slot | File |
|---|---|
| `petSfx` | `cat_purr.wav` — ~2.4s, loop-safe (seamless middle region) for variable pet-hold duration |
| `playSfx` | `cat_meow_01.wav` |
| `feedSfx` | `cat_meow_02.wav` |
| `celebrationSfx` | `cat_meow_joyful.wav` — happy upward "chirrup" flick |
| *(spare, unused)* | `cat_meow_03.wav` — extra alt-take if more variety is wanted later |

This should **replace** Cat's current `playSfx`/`feedSfx`, which point at real recordings (`Assets/cplomedia/Animals/SW_Cat03.wav` and `SW_Cat05.wav`) from the original Phase 7 wiring — same tone problem as the 35-animal substitution pass.

## Status: the other 30 species (41 silent roster entries) — SOURCED, NOT YET DOWNLOADED

These are exactly the "41 unmatched, no defensible substitution available" entries named in the execution plan: Anteater (A/B), Armadillo (A/B), Bear (A/B), Boar (A/B), Camel (A/B), Chameleon (A/B), Chipmunk, Crocodile (A/B), Giraffe, Hippo, Iguana (A/B), Kangaroo, Koala, Malayan Tapir, Meerkat, Mermaid, Mole, Otter, Pangolin, Platypus (A/B), Porcupine, Possum (both entries), Raccoon, Red Panda, Rhino, Skunk, Sloth, Squirrel (A/B), Turtle, Whale.

Candidates below are royalty-free sound effect pages (Pixabay / Mixkit / OpenGameArt / Freesound) — **links to download, not files already in this repo.** A human needs to open each link, confirm it still sounds right, download it, and drop it into `Assets/_Game/Audio/SFX/Animals/<Animal>/` before any wiring tool runs. Do not bulk-scrape these automatically — several need attribution credit (flagged below) and a couple are marked as weak matches worth a listen before committing.

Full sourcing spreadsheet (same data, with color-coded flags): `Concept/Rainbow_Zoo_Animal_SFX_Tracker.xlsx`.

### Color key / flags carried over from the spreadsheet

- **Substitute** = no real species-specific cartoon sound exists (true for most of these — anteater, armadillo, pangolin, platypus, iguana, mole, tapir, meerkat, koala, turtle, skunk...); a generic cute squeak/chirp/chitter stands in instead.
- **Attribution required** = CC-BY or CC-BY-SA licensed — credit the named creator in the game's credits screen before shipping. CC-BY-SA also carries a share-alike condition, worth a license check.
- **Reused** = the same file was the best match for more than one animal (e.g. "Cute Animal Chitter" covers Otter/Possum/Raccoon's Joyful slot) — pitch-shift or re-EQ each reuse so they don't ship as literal duplicates.

### Known weak spots

- **Camel** — no clearly cartoon-tagged candidate found anywhere; both picks are closest-available, verify tone before committing.
- **Whale** — no cute cartoon whale vocalization exists in these libraries; Base leans ambient/natural, Joyful is a generic slide-whistle stand-in.
- **Rhino (Base)** — realistic-sounding snort; consider pitching up to match the cartoon tone.

### Recommendation

About a third of this roster has no real species-specific sound in any free library and leans on the same small pool of generic Pixabay "Cute Animal Squeak 1-5" / "Cute Animal Chitter" clips. If distinct per-animal character matters more than sourcing speed, the procedural-synthesis approach already used for Cat (custom formant-shaped vocalizations) would give every animal its own distinct voice instead of sharing generic squeaks across a dozen species — ask Liz which she'd rather have before finishing this download pass.

### Full candidate table

| Animal | Variant (→ slot) | Match Type | Source | License | Attribution | URL | Notes |
|---|---|---|---|---|---|---|---|
|---|---|---|---|---|---|---|---|
| Anteater | Base | Substitute | Freesound | CC0 | No | https://freesound.org/people/Breviceps/sounds/468443/ | Soft rubbery squeaky-toy sound; snuffle/snort stand-in (no real anteater cartoon SFX exists) |
| Anteater | Joyful | Substitute | Freesound | CC0 | No | https://freesound.org/people/Breviceps/sounds/705839/ | Higher-pitched, brighter squeak - excited reaction variant |
| Armadillo | Base | Substitute | Mixkit | Free for commercial use | No | https://mixkit.co/free-sound-effects/squeak/ | Category page, not a direct link - find 'Little cartoon creature hiccup' on the page |
| Armadillo | Joyful | Substitute | Freesound | CC0 | No | https://freesound.org/people/shyguy014/sounds/463789/ | Mouse Squeaks.wav - bright, sharp rodent-style squeak |
| Bear | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/people-beraji-315854/ | Tagged Bear, Cute - distinct from the site's many harsh realistic growl/roar clips |
| Bear | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-beraji-2-316298/ | Same Bear/Cute tag pair, second take - good base+reaction pairing |
| Boar | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-071813-wild-pig-cartoon-83284/ | Explicitly tagged wild/pig/cartoon - stylized, not a flat field recording |
| Boar | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-oink-oink-228771/ | 'Oink-oink' - tagged Funny/Cartoon/Happy/Cute |
| Camel | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-camel-male-sound-effect-370202/ | WEAKEST LINK - no clearly cartoon-tagged camel sound found; verify tone before use |
| Camel | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-camel-sound-effects-still-pending-for-weeks-540233/ | Grunt/Snort tags under Film & SFX (more processed than Nature clips) - verify energy on page |
| Chameleon | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-chameleon-sound-159472/ | Page describes it as a funny/quirky AI-generated chameleon squeak, built for comedic/animated use |
| Chameleon | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-quirky-electronic-bubbling-sound-27371/ | Playful 'bubbly' electronic texture - good tongue-flick/color-shift reaction stand-in |
| Chipmunk | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-funny-cute-chipmunk-message-notification-sound-effect-sfx-1-337212/ | Funny/cute chipmunk notification blip - chirpy, not a field recording |
| Chipmunk | Joyful | Species-specific | Freesound | CC-BY 4.0 | Yes - credit dersuperanton | https://freesound.org/people/dersuperanton/sounds/436168/ | 'Laughing Mouse Squirrel Cartoon' - explicitly cartoonish cute squeaky laugh |
| Chipmunk | Alt Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-chipmunk-laughter-322856/ | Extra option if the primary Base feels too similar to the Joyful pick |
| Crocodile | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-tiny-croc-chirp-40638/ | Tagged Cute/Adorable/Exotic, but page copy calls it 'lifelike' - verify on listen |
| Crocodile | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-squeak-3-188099/ | No genuinely excited croc sound exists - cheerful cartoon squeak stand-in |
| Giraffe | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-squeaky-giraffe-toy-to-eat-22550/ | Giraffe-named toy squeak; page calls it funny, recommended for cartoons/comedy |
| Giraffe | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-5-188096/ | Real giraffes are near-silent - generic happy/cute/playful squeak stand-in |
| Giraffe | Alt (optional) | Alt/optional | OpenGameArt | CC BY-SA 4.0 | Yes - attribution + share-alike | https://opengameart.org/content/giraffe-hum | Literally titled 'giraffe humming' - species-specific but neutral tone; share-alike clause, check before commercial use |
| Hippo | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-plastic-laughing-hippo-35181/ | 'Plastic laughing hippo' toy - quirky mechanical squeaks/rattles |
| Hippo | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-hungry-hippos-scream-226113/ | 'Hungry hippos scream' - funny dramatic vocal scream, suggested for comedy/memes |
| Iguana | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-1-188097/ | Iguanas have no real vocal call - cute, high-pitched, cartoonish squeak stand-in |
| Iguana | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-2-188095/ | Confirmed cute/adorable/happy/silly/playful tags |
| Kangaroo | Base | Substitute | Freesound | CC0 | No | https://freesound.org/people/Breviceps/sounds/468443/ | Springy squeaky-toy honk; tags include cartoon/clown/toy - fits a bouncy kangaroo idle |
| Kangaroo | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/musical-kangaroo-beatdown-78832/ | Cartoonish comical fight/boxing punch effect (impact, not a vocalization) - energetic bounce reaction |
| Koala | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-squeak-002-31515/ | 'Squeak 002' - Comic/Cartoon tagged, high-pitched toy-squeak voice |
| Koala | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-alien-noises-291369/ | 'Cute Alien Noises' - playful squeaky cartoon-creature vocalization |
| Malayan Tapir | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-tiny-squeak-toy-1-180436/ | 'Tiny Squeak Toy 1' - short, soft snuffly squeak |
| Malayan Tapir | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-short-squeak-39519/ | 'Short Squeak' - funny/energetic rubber-toy squeak |
| Meerkat | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-squeak-toy-3-174454/ | 'Squeak Toy 3' - cute/cartoon-tagged quick chirp-squeak |
| Meerkat | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-baby-squeak-toy-1-183911/ | 'Baby Squeak Toy 1' - bright, energetic high-pitched squeak |
| Mermaid | Base | Species-specific | OpenGameArt | CC-BY 3.0 | Yes - credit poots (rec.) / AntumDeluge (upload) | https://opengameart.org/content/mermaid-song | Fantasy creature, not a real animal - melodic hum/song clips tagged mermaid/sing/siren |
| Mermaid | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/musical-fairy-dust-magical-chime-576279/ | 'Fairy Dust Magical Chime' - dreamy twinkling chime, tagged Cute/Fantasy/Sparkle (AI-generated) |
| Mole | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-squeak-toy-1-174452/ | 'Squeak Toy 1' - soft cartoon squeak, cute/playful tags |
| Mole | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-creature-look-out-88864/ | 'Cute creature look out' - high-pitched cartoon creature exclamation |
| Otter | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-ottter-352821/ | 'OTTTER' - page describes it as lifelike otter barking/chattering, tagged Cute/Otter |
| Otter | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-chitter-487653/ | 'Cute Animal Chitter' - high-pitched chittering, good otter-chatter energy match |
| Pangolin | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/people-sniffing-animal-sound-447139/ | 'Sniffing Animal Sound' - snuffly nose sound fits a ground-foraging snout |
| Pangolin | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-1-188097/ | High-pitched cartoon/playful squeak |
| Platypus | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-2-188095/ | Tagged Cute/Adorable/Cartoon, made for cartoons/kids content |
| Platypus | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-squeak-3-188099/ | Same cute/cartoon squeak family, more energetic take |
| Porcupine | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-squeak-4-188098/ | Real porcupines do squeak/grunt, so a cute rodent-style squeak is a reasonable stand-in |
| Porcupine | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-rat-squeaking-sound-effecthd-570216/ | 'Rat Squeaking' - tagged Cute/'Ratatouille', rapid excited squeak |
| Possum (entry 1) | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-chitter-487653/ | Real opossum calls are hisses/growls, not cute - cute high-pitched chittering stand-in |
| Possum (entry 1) | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-5-188096/ | Cute/happy/playful tagged squeak |
| Possum (entry 2) | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-chitter-487653/ | REUSED from Possum entry 1 - no second distinct cute possum candidate found; consider a pitch-shifted variant instead |
| Possum (entry 2) | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-cute-animal-squeak-5-188096/ | REUSED from Possum entry 1 - same caveat as Base above |
| Raccoon | Base | Species-specific | OpenGameArt | CC BY 3.0+ | Yes - credit jnargus (recording) / AntumDeluge (upload) | https://opengameart.org/content/raccoon-chatter | Baby raccoon chatter, species-accurate but more naturalistic than pure cartoon - verify on listen |
| Raccoon | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-animal-chitter-487653/ | Cartoon-tagged high-pitched chittering works well as an energetic reaction |
| Red Panda | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-guineapig-47614/ | 'Guineapig' squeak/wheek, tagged Cute/Chitter - small high-pitched stand-in |
| Red Panda | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-chitter-chatter-of-chipmunks-82005/ | 'Chitter chatter of chipmunks' - cartoon-styled, funny/giggly tagged |
| Rhino | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-rhino-170186/ | Short snort/grunt; page calls it realistic - consider pitching up for a cartoon-cute idle |
| Rhino | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/musical-rhinoceros-trumpeting-musical-72155/ | Stylized 'musical' rhino trumpet (horn+animal blend), marketed for cartoons/comedy |
| Skunk | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-squeaky-toy-2-44491/ | Classic cute rubber squeaky-toy squeak - no skunk vocalization exists in cartoon style |
| Skunk | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cute-creature-sing-95585/ | Creature vocal tagged Cute/Cartoon/Happy |
| Sloth | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-sloth-inspired-imaginary-sound-no2-124166/ | 'Imaginary sloth' series - lazy sighing groan, explicitly designed for cartoons/animations |
| Sloth | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-sloth-inspired-imaginary-sound-no15-151509/ | Same series, tagged Cute/Cartoon, described as 'cute and curious' - brighter than base |
| Squirrel | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-squirrel-weird-squeek-77mel-190702-62203/ | Quirky comedic 'weird squirrel squeak', pitched for animations/humorous content |
| Squirrel | Joyful | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-chipmunk-laughter-322856/ | High-pitched squeaky giggle laugh, tagged Funny/Cute |
| Turtle | Base | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-small-creature-270041/ | Turtles are essentially silent in reality - tiny-creature chirp/sing, tagged Cute/Fantasy |
| Turtle | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/people-mr-turtle-man-91628/ | Page describes it as 'a funny and cute cartoon voice' shouting excitedly - it's a voice clip, not a creature SFX, but thematically on-the-nose |
| Whale | Base | Species-specific | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/nature-whale-song-382729/ | Calm/melodic whale tone, closest 'chime-like' option found - leans ambient/natural, verify on page |
| Whale | Joyful | Substitute | Pixabay | Pixabay Content License | No | https://pixabay.com/sound-effects/film-special-effects-cartoon-slide-whistle-up-1-176649/ | Whimsical rising cartoon slide-whistle - common cartoon shorthand for a happy spout/call |