# Project Rules & Guidelines

You are an expert AI assistant maintaining this C#/WPF/.NET 10 project.

## Core Principles
- **Standards**: read `docs/CodingStandards.md` and follow it.
- **Structure**: prefer small files and atomic commits.
- **Git**: detailed commit messages, **never push** — pushing is the user's call.
- **A feature is one commit.** A correction to an unpushed change belongs to that change: amend it, or squash with
  `git reset --soft <base>` and one message for the whole, rather than stack a follow-up reading "fix the last commit". A commit
  in history should be one decision that builds, passes and reads on its own. *Atomic* means one logical change, not one editing
  session: findings on the same feature group together, docs edit explaining them included. Only history the user has not
  pushed is ours to rewrite.
- **Tracked files under `docs/` are exactly four**: `docs/DesignNotes.md`, `docs/CodingStandards.md`, `docs/ReleaseChecklist.md`,
  `docs/TtsPacks.md` (the `.gitignore` whitelist). Anything else under `docs/` is a local working note: never `git add`
  it, never assume it exists in a fresh clone, delete it once its durable half is in `DesignNotes.md`.
- **A comment may not cite what a fresh clone cannot read**: no non-whitelisted `docs/<note>.md`, and no type or UI verb
  that no longer exists. If a name in a comment has zero declarations (`rg -c '\bTypeName\b'`) the comment is fiction.
- **A sample is cited by shape and number, never by file or by player.** In `docs/`, in a comment, and in a commit message:
  "the 998 MB raid capture", "a group capture", "a heal-over-time capture" — not `eqlog_<name>_<zone>-<date>.txt` (the corpus is
  gitignored, so that citation points nowhere a reader can go) and never a character's name beside its parse numbers. Format-era
  words (`EMU`, `TSS`, `Heroes Forge`) and game content names (NPCs, spells) are vocabulary, not references. Where a name *is* the
  subject write it as a role: `<owner>`, `<pet>`, `<boss>`. Test **data** keeps its invented names — several (`Strangle`, `Rune`,
  `Mojo`) are chosen because they collide with spell words, which is what those tests pin — and the gated real-log test keeps the
  literal filename it must find on disk.
- **Numbers and history live in `docs/DesignNotes.md`**, not here: this file states the law and the anchor, and points.
- **A DesignNotes section is the law plus what must not break**, readable in a minute by someone about to change that area — detail only
  where the subject is genuinely easy to break. No dates on headings or as labels (git answers "when"), no per-commit validation tallies
  ("2,641 tests pass" is stale the next commit — name what is pinned and by which test), and one section per decision, not one per session.
- **No heavy dependencies** without explicit user approval.

## Build (Linux, this machine)
- `export PATH="$HOME/.dotnet:$PATH"` first — .NET 10 SDK in `~/.dotnet`; system dotnet 8 fails `global.json`.
- Full solution: `dotnet build EQLogParser.sln -p:EnableWindowsTargeting=true`.
- **Zero warnings, counted not hoped for**:
  `dotnet build EQLogParser.sln -p:EnableWindowsTargeting=true --no-incremental --nologo 2>&1 | grep -cE ": (warning|error) [A-Z]+[0-9]+"`
  prints `0` before a commit. `--no-incremental` is load-bearing (MSBuild only reports for projects it rebuilds). Fix causes,
  not the count: never introduce warning suppression to make the gate pass. Existing exceptions are listed in CodingStandards.
  Use `#nullable enable annotations` when a nullable-oblivious file needs annotations.

## Testing
- `dotnet test EQLogParser.Test/EQLogParser.Test.csproj` is the headless suite (plain `net10.0`).
  `EQLogParser.Wpf.Test` targets `net10.0-windows`: it **builds everywhere and runs only on Windows**, so a Linux run says
  nothing about it — never claim a WPF test passes from here. A `[TestMethod]` grep is not an executed count.
- **Real logs are gitignored**: `local/logs/live/` (live format) and `local/logs/emu/` (THJ/TSS/Heroes Forge shapes).
  Gated tests run them with **`EQLP_EMU=1`**, which sets `AppSettings.IsEmuParsingEnabled` for a `PipelineHarness` run and
  restores it after (process-global; live logs misparse with it on).
- **A gated real-log test is disposable; a print harness is not a test.** Once its question is answered, delete the gate
  and move the numbers to `DesignNotes.md`. Keep a gate only when something must be *asserted* on data no fixture reaches.
- **No GC/allocation probe tests and no perf-debug code** (2026-11): heap ledgers, allocation floors, `GC.Collect`+probe
  assertions all went. The only perf surface left is `StatsBuildTrace` (per-stage milliseconds + allocated bytes on the
  Debug line) and `GcTidyUp` (see Memory). If a specific path needs measuring, instrument it temporarily and delete it.
- **Process-global test state**: FCT dials (`FctScale.*`, `FctLayout.*`) reset via `FctAmbient.Reset()` in
  `[TestInitialize]`; both assemblies declare `[assembly: DoNotParallelize]`; `ClassificationRules.FailFastStages = true`
  is set in each `[AssemblyInitialize]` so a dying rule stage rethrows with its stack in tests instead of reading as
  "the rules found nothing" (only `ClassificationRuleHealthTest` flips it, and restores it).
- **The spell/data files are parsed once per test process** (`PipelineHarness.SharedDataStore()`, and `EQDataStoreTest`'s
  store cache keyed by the label set it was built with): constructing an `EQDataStore` costs ~0.6 s and five classes used to pay
  it per test — most of the suite's wall time. A test needing a store under different conditions (missing data files, its own
  class labels) builds its own; everything mutable is still cleared per test.
- **A `PipelineHarness` timeline is SEEDED, not classified.** `RunFileDerived` runs `RegistrySeed.Apply` and no rule stage, so
  `IdentityAt` answers from saved memory alone — it read Player 534 / Npc 0 / Merc 0 on a capture whose real census is Player 737 /
  Npc 644 / Merc 16. Any verdict question calls `ClassificationRules.Apply(run.Facts, run.Timeline, run.HealFacts)` over that seed
  first (`DamageBoardGoldenTest` does). Numbers and the story: docs/DesignNotes.md → "Being healed by a group spell: measured
  as identity evidence for the HEALED name".
- **`PipelineHarness` clears the stores** (`PlayerRegistry`, `RecordsStore`, `DamageLineParser.ResetProcessState`), so
  re-parsing a fixture in one process cannot double counts, and `RegistrySeed` contributes nothing — tests that need seed
  memory must build it themselves; tests that need healers as healers must give them an evidence line (`EvJoinedRaid`), not
  a registry entry.
- **WPF tests run MTA**: constructing any `FrameworkElement` needs `Sta.Run(...)`; every DependencyObject read belongs
  *inside* the body (capture plain bools, assert outside); flush at the priority handlers queued at (**Normal**, never
  lower). The assembly's `[AssemblyInitialize]` sets `SyncfusionLicenseProvider.IsLicenseExceptionShown` before any
  `SfDataGrid` is built, or an unlicensed process wedges inside the grid constructor. Neither app nor tests call
  `RegisterLicense` directly — both go through `SyncFusionUtil.LoadLicense()`.
- **Identical input gives identical output in one process** (`CaptureReproducibilityTest`); do not remove resets from the
  harness or re-isolate what measurement already ruled out.
- **No manual test-step checklists, anywhere.** A Windows-only behaviour is decided, not deferred: its rule goes in
  `docs/DesignNotes.md` as what must not break, with a plain "no test reaches this" where that is the truth. Do not write
  "verified on Windows", do not park the question in a list of manual steps, and do not cite a checklist as the reason
  coverage is missing. `docs/ReleaseChecklist.md` is the release process — installer contents, signing, the version bump,
  the update and download links — and a feature change does not add a section to it.

## Parsing, records, facts
- **Reading a log is ONE stream in file order** — one reader, one capture, no cut in the middle. This is not a
  performance opinion: four carries (`DelayCritRecord`, `LastCrit`/`OldCritData`, `PreviousAction` →
  `DeathRecord.Previous`, `RandomPlayer` + `LastRolledLine`) depend on an earlier line, and a seam puts that line in
  another reader's hands, so a critical hit loses its tag, a death loses its last sentence, and a dice roll vanishes.
  Live parsing structurally cannot hit this, so any repair is machinery that exists only because a file was cut — the
  parallel loader that needed it was measured, shipped and backed out the same day. `ParseLane` stays (per-stream events
  and carries; more than one reader can be alive over one file via triggers). Never reintroduce range reading, shard
  merging, or per-seam seeding/reconciliation without that section. See docs/DesignNotes.md →
  "Parallel loading: measured, shipped, and backed out".
- **A recognized line is taken.** `PreLineParser.NeedProcessing` sets `found = true` for every shape it consumes — the
  tilde emote (`~ Kizant wonders.`), `Targeted (NPC)`/`Targeted (Player)`, guildmate achievements, raid/group join-leave,
  raid leader, drink/eat — so the four real parsers never re-walk a line that already paid for itself. Each branch's slice
  needs its **own** length check (prefix 14–17 chars, name at 15/19): a bare prefix is claimed, not sliced.
- **A name id is an `int`** (`InternName` and every `*Idx` field on every fact kind). It used to be a short, which capped a capture
  at 32,767 distinct names and threw **on the ingest path**, where the per-line catch swallows it — a long capture silently stopped
  recording rows with no crash and no warning. Fact rows are therefore **28 B** (damage — its amount shares the padding above
  `ModMask`; healing is **32 B** because it carries two amounts and had none to borrow), not 24; that trade was argued once, do not re-litigate
  it cheaply (`docs/DesignNotes.md` → "A fact row is 24 bytes…" carries the numbers). Cold id columns are **zigzag varints** so widening
  costs 1-3 bytes a row in a blob rather than a fixed 4 — the cold-store halving guard is what caught the fixed-plane version, so keep it
  asserted. `ushort` (65,534 slots) was considered and rejected as not enough; subtype/spell-sub ids stay `ushort` deliberately.
- **A record carries only what its own lines can write.** `OverTotal` lives on `HealRecord`, not `HitRecord`; nothing in the
  codebase takes a `HitRecord` (`StatsUtil.UpdateDamageStats(DamageRecord)` / `UpdateHealStats(HealRecord)`,
  `LineModifiersParser.UpdateStats(short mask, long total, …)`). `DamageRecord` deliberately has no defender owner, but
  `CheckOwner(defender, out _)` stays in its `CreateDamageRecord` — registering the pet with its player is why it runs.
  A miss must not spend its modifier mask (`(Riposte)` rides on a line the parser called a miss), which is guarded in
  `UpdateDamageStats`, not in `LineModifiersParser`.
- **An outcome word decides; a tag never un-happens it.** Riposte/block/parry/dodge lines always produce a record;
  sub-setting happens off `record.ModifiersMask` (`LineModifiersParser.IsRiposte` = Riposte without Strikethrough), never by
  dropping the line. A name never keeps the sentence's period (`from <blank> by Y.` spell names).
- **One swing can be two lines; its credit belongs to the selected board walk.** Both records/facts stay. Each builder uses
  `DamageSwingAccounting` after selection and filtering, per fight/direction: same names, compatible Strikethrough tags, within
  one second, newest wins, consumed once. Never annotate captured records, pair untagged defenses, ignore direction, or discard
  unmatched sentences. `DamageSwingCredit` removes the repeated attempt/tag; `Unspent` takes Riposte with Strikethrough.
  Tanking `RiposteHits` counts protected defensive sentences only, not pierced defenses or the NPC's return-hit modifiers;
  outgoing riposte hits/damage remain counted. `MeleeUndefended` is counted per unstruck landed hit, never subtracted. Pin the fact-to-board round-trip, not just
  parser events. See docs/DesignNotes.md → "One swing, two lines: the outcome sentence and the number line".
- **A heal's healer is the subject of its own sentence.** A pet's `Mark of the Righteous` tick belongs to ``X`s pet`` —
  the owner cast nothing at that moment and the raid's cleric cast the shield minutes earlier — with the owner riding
  beside it as `HealFact.FlagOwnerInLine`; an item `` `s ward`` folds to the player who dropped it (parse-time, so no
  surface gets its own ownership rule); a mob keeps its spaced name, and an auxiliary is not part of one (`The gods
  have` → `The gods`); and nobody named means nothing stored — passives, `has been`/`have been`, cast-less spell subjects
  (`IsSubjectIsSpell`). `HealCreditLawTest`.
- **EQ prints some HOT ticks negative** (`… over time for -146133 (47344) hit points …`) and the target was healed by that
  magnitude: strip the sign for HOT only, and a paren sitting below the landed amount may never post a negative overheal.
- **A heal line says almost nothing about who is a player.** Being seen healing claims nothing (R15 reads heal evidence
  only from casters whose own identity is raid-side at `Strong`); being healed stays Medium, below a `Targeted` frame —
  that ordering is why R18 exists; and spells.txt cannot identify a group heal (Target is 0 on 61,344 of ~63,000 rows,
  every real raid heal included), so do not build an identity lane on it. Numbers: docs/DesignNotes.md →
  "Every dropped heal line, named".
- **An amount is a 48-bit magnitude (0 … 2^48-1) and it is refused, never clamped**: `TextUtils.ParseAmount` answers -1 outside the domain and
  the fact constructors throw on what cannot be stored. Invalid landed amounts make no row; an invalid optional heal ask retains the zero fallback.
  `ParseUInt` stays uint on purpose — its clock and
  loot callers need a wide token to fail. Amounts travel wide from parse to board (records, `Attempt`, `DataPoint`, `DerivedFight`, export);
  saturating a max or histogram at the old ceiling is forbidden because a fake maximum is indistinguishable from a real one. Numbers and cost:
  docs/DesignNotes.md → "Amount widths measured across 44 million hits: 48-bit damage and healing".
- **A record's kind is one byte**: `HitLabel : byte` + `HitLabels` pairs each word with its `Labels` constant, so
  `record.Type` still returns the interned literal. `None` reads back as null; a word outside the table maps to `None` and
  is counted in `HitLabels.Unmapped`, never guessed (ordinal matching). Size is pinned by `Unsafe.SizeOf<HitLabel>()`.
- **A maybe may not charge every no**: lazy candidates (`ReceivedSpell` allocates only via `AddAmbiguity`; readers ask
  `HasAmbiguity`; the unambiguous answer is ONE shared empty list, asserted with `AreSame`).
- **Entity names are looked up without case** (`PlayerRegistry`, `EntityTimeline` identity/affiliation keys,
  `DamageFactTable.InternName`, which stores `CapitalizeFirst(name)`); subtype/label tables stay ordinal. A name comes from
  a subject span, never "the token after some punctuation" — `Rk. II` is not a sentence end (`IsSentenceEnd`).
- **A parser placeholder is never a person**: `ParserUtil.IsUnattributedName` (`Labels.Rs`, legacy `Labels.Unattributed`,
  `Labels.Unk`) is the one recognizer; R7 skips those names as attacker, counts them unclassified as defender. The source-less
  damage-shield bucket keeps its familiar **Reverse DS** name; its records remain Damage Shield.
- **Chat is a closed claim list**: R3-chat claims a speaker only on guild/raid/group/fellowship — never tell/shout/ooc/zone
  chatter (bazaar hailers, and those names sit in `npcs.txt`), never `begins singing`. The one announcement shape is
  **R22-guildmate** (`Your guildmate X has completed …`, fire-only, letters-only name). Display words say *Achievement*, never
  "guildmate"; the code word stays `R22-guildmate`.
- **Corpses need no rule**: a raised corpse fights as ``<master>`s pet``, so R5 already credits the master. Never mint a
  pet label for one, never decide side or identity from the `'s corpse` shape (it also carries boss DoTs and respawning
  husks).
- **An eye is not a combatant**: `Eye of <name>` is refused at the door of both fact tables; `EvEyeOwnedStrike` claims the
  *striker* Player (R19) — never the eye, never an owner, never from the cast line. The countable-eye list is closed at three.

## Memory, facts storage, GC
- **Healing is a second fact table** (`HealFactTable`) sharing only the name pool and sequence counter with damage
  (`IFactTable.NextSeq()`); quiescence counts heals too (`DeriveEngine.CapturedTotal`). Struct size is asserted
  (`AFactIsItsMeasuredSizeNotWishes`) — field order wide→narrow; clock and id widths are measured in the size tests,
  with their storage decisions in `docs/DesignNotes.md`.
- **A fact carries what its own line says, never what the registry believed**: only `LineDerivedFlagMask` bits appear on a
  fact; registry verdicts travel as `IdentityEvent`. Retired bit values stay retired (old `.spool` files hold them).
- **Chunks go cold, rows never move**: a superseded chunk encodes (delta varint + fixed planes + Deflate at the one level `FactChunkCompression` names — not a format version, the blob is plain Deflate either way) and its row array
  is dropped; publish the blob before clearing the slot, encoding verifies by decoding inside a catch, ordinals remain the
  currency (`At`/`RefAt`/`FactsIn` decode on touch), and `EstimatedBytes` counts blobs because it feeds the spill trigger.
- **Doubling still applies to the small queues**; `CompactRows` reclaims slack **once per doubling** under `_gate` with a
  16-row floor (an empty array cannot grow), and a shrink renumbers nothing.
- **A capacity hint belongs to the door that reads**: `FactCapacity.HintForOpen(minBack, fileBytes)` hints only
  `minBack < 0`; `minBack == 0` is follow-from-end and must not precommit the file. `origin` has no default value.
- **A board-row read does not allocate**: `PlayerRegistry.GetPlayerClass` binary-searches inside the per-name lock rather
  than copying the boundary list out.
- **Only an INSTANCE method group allocates** — measure before caching a delegate (`LogProcessor._addMerc`).
- **GC policy is not ours to tune**: ship Server GC + concurrent collection with the default `Interactive` mode and set no latency mode
  anywhere. `Batch`, `SustainedLowLatency`, `LowLatency` and workstation were all tried on 2026-10-13; all lost (`docs/DesignNotes.md` →
  "Garbage collection after loading a log").
- **GC**: forced collection runs at **two labelled moments only** — a load that actually read lines (`LogReader.LoadAllocatedGarbage`) and `Clear All` after its
  re-open — both on a **pool thread**, each labelled `PostLoadCleanup.Notice` in the status line AND on the fight list's band, because a pause with a name reads as
  work and a silent one reads as a hang. A load **arms** after 100 % and the parse drain (`ArmLoadTidy`) and **pays** when that capture's first board trio answers (`PayOwedLoadTidy`, on the
  build's worker, before the grids repaint): at the read's end there is nothing to collect, because concurrent GC swept the read *during* the read — the first derive
  and its boards are what allocate. A blocking collection suspends **every** managed thread, dispatcher included: never design or claim for painting *through* it. The
  **band is what waits** — `PostLoadCleanup` marks on arming and the payer releases in a `finally`; a pass releases its hold only while it still owns the capture (a door's
  `Reset` already did it, and releasing after would steal the replacement's), the capture doors call `Reset`, and `FightTable` will not hide its band while a hold stands,
  with a deadline of its own so an unpaid debt cannot park it. No backstop timer and no tickets: a capture that never answers a board trio pays no load cleanup, and its
  band says so in Debug. The band's words follow what is actually happening — *Building the Fight List…* through the derive, *Cleaning up…* only while the collector runs.
  Stats builds ask nothing and pay nothing; only the FIRST trio pays, once per capture. GC.Collect is not cancellable, so ownership is asked BEFORE starting; never collect
  on the parse path. Measurements and the trade taken: `docs/DesignNotes.md` → "Garbage collection after loading a log".

## The derive engine
- **`DeriveCadence.Decide(...) -> { None, ProjectionOnly, Full }`** is the only rule (Core, dispatcher-free). Check order:
  nothing new ⇒ `None`; count held still ⇒ `Full`; growth rate ≥ `BulkFactsPerSecond` parks **both** lanes; full clock due ⇒
  `Full`; cheap clock due ⇒ `ProjectionOnly`. Bulk **parks**, it does not fire. Every threshold is a duration or a rate, never
  a tick count. Opening a derived meter forces `RederiveAsync()`.
- **Overlay accounting and display retention are separate** (`DamageOverlayLifecycle`): On Kill selects live fight instances,
  drops each completed life immediately from ongoing totals, and gives each survivor the full engagement gap. Only when no live
  fight remains may it display the final completed result briefly; that result never joins the next pull's accounting. Timed modes
  retain completed fights until their configured quiet period. Explicit Reset cuts records; X-close does not reset; lifecycle state
  retains no engine or rows. Opening accepts recent completed one-shots and deduplicates by fact ordinal, not log second.
  Outgoing activity obeys damage exclusions; incoming activity remains eligible. The dispatcher expires the last verified
  presentation even while counting is busy, and late results must still be fresh. Window close requests carry their owning
  instance; replacing a window retires the old one without allowing its callbacks to clear the replacement. See
  `docs/DesignNotes.md` → "Damage overlay: fight accounting and display retention", "Damage meter presentation expiry and ownership".
- **Only a gesture stamps the re-derive ledger** (`DeriveRequests`); the pump dispatches through `StartPass`, which stamps
  nothing, and paying a debt may not take one out.
- **Two clocks**: `Full` is paced by `_sinceFullPass`, the cheap lane by `_sinceAnyPass`; only a pass that classified may
  restart the full clock, write the ledger, or emit an Info line. The cheap lane runs no rule book: it projects over the
  `EntityTimeline` INSTANCE the last full pass published — frozen and never mutated (docs/DesignNotes.md → "A published timeline is
  frozen") — so `StateStamp()` stays put and the stamp gate keeps folding from its watermark.
- **A pass continues where the last stopped** (`FightProjectionCache`: rows, open/closed per name, death queues, and the
  `FightFactIndex` travelling with them). A carry needs `ProjectionState.Covers(facts)` **and** a matching
  `EntityTimeline.StateStamp()`; a moved verdict buys a full rebuild. The digest is incremental (added, commutative; never
  timestamps, never volume) and leans on classification being append-deterministic.
- **Classification is incremental per rule**: each gated rule keeps its own cursors/aggregates + **registers every claim it
  makes** for replay, and compares the boundary stamp at its own stage entry. Unfreezing resets the cursor with the aggregate.
- **Failure degrades one stage at a time**: `RunStage` guards each rule (a throw keeps what it added), reports on
  `ClassificationOutcome.FailedRules`, retires a rule after five consecutive failures; session-level throws retry through one
  Core decision (`DecideFailureRetry`: 1 s → 60 s, never into a load, capped quiet retries then one parked line). A latched
  auto-derive-off and a manual "re-derive" recovery are both gone.

## Identity: rules, words, and their doors
- **Vocabulary is closed everywhere.** `IdentityKind` (Player/Pet/Merc/NPC/Spell), `IdentityVocabulary` words,
  `OwnerSuffixes` (`` `s pet|warder|ward|familiar|mount`` — one list, read by `ClassificationRules.OwnerInName`), class-safe
  spell families, and the eight victim sentences. A new entry arrives with data, a word, and tests.
- **Classify before asking an identity question in a test**: a seeded timeline without `ClassificationRules.Apply` is the
  wrong side of every measurement (350×). Build `EntityTimeline` + `RegistrySeed.Apply` + `ClassificationRules.Apply`.
- **`Unknown` means "no rule placed this name"**, never "not one of ours". Spell names belong to neither side.
- **Direction and ownership**: a charm window is the NPC's death (`EndReason = Charmed`, pet deaths inside stay on the
  fact), a charmed mob becomes a hidden `RaidPet` row whose damage still reaches boards (`CharmPetRows`), a charm-flipped
  defender is the only exemption from the friendly-fire drop, and a row's direction windows are written by the same
  `aimedAtOwner` comparison that splits `DamageToOwner`/`DamageByOwner`/`FightFactIndex`. **Damage our own side earns
  nothing**, including attacks on our ordinary pets; restoring pet tanking must never restore friendly-fire credit.
- **The tank board includes players, pets and mercs**, decided by `FightProjection.FactTarget` (`AtOwner` / `RaidSide` /
  `Neither`): ask `IsConfirmedRaidPersonAt` first, admit other player-side defenders away from the anchor, then ask
  `AtOwner` before the Unknown-victim fallback. `IsRaidVictimAt` is exclusion, not proof. Every defender keeps its own
  tanking row — no owner folding — and **Show Pets** changes visibility only. See docs/DesignNotes.md →
  "Pet tanking: the Show Pets option loses its input".
- **Rule basics**: R4 claims a caster from a versioned class-safe family rank (rank must be the whole tail and exist in
  `spells.txt`; new content is silent, never guessed); `Life Burn` declares `SpellClass.Nec` **overriding** the file's bad
  Shaman half; a multi-bit family means "no class label", and seeding REMOVES any generic label for such a rank (Battle
  Leap/Warcry). R5 ownership sweeps the name pool (a comma in an owner text claims the pet, not a raid member);
  `X is called to it owner.` names the **summoner** (`R5-companion` → Player), never the summon; R6-npcdb ⇒ NPC — Medium for a
  spaced name, `Listed` (20) for a bare word, which beats remembered and seeded grades but never a line this capture printed;
  R14 article ⇒ NPC at Medium; R15 needs ≥10 heals from ≥2 Strong casters and any swing back vetoes; R17 drink/eat names a player; R21 types **Spell** only from a parser-recorded effect slot
  (`… from X by .`, `… damage by X.`, `You have taken … from X.`) at `SpellShape` (25, below Medium), with no pencil — a spells.txt
  name or another caster's spell operand claims NOTHING, and a name also seen attacking, defending, healing or being healed is a
  combatant, not an effect; R24-petslot: `Target = Pet/Pet2` in the
  spell data makes the *defender* a Pet (ask `GetSpellByName`; damage lines only; never invents an owner); R25-roster and
  R26-savedpet claim Unknown-only names in their own folder's pool, last, at Strong; **R27-mercdb** (`mercs.txt`, the bot
  table) claims its names **Merc at `MercDatabaseStrength`**, above `TargetedNpcStrength` but below positive player proof,
  and runs BEFORE R6, which then skips those names.
- **A mercenary is player-side already, so a bot needs no second door.** `IdentityKind.Merc` answers `IsPlayerSide` and
  `IsConfirmedRaidPersonAt`, so an R27 name never opens a fight-list row, its damage and healing are credited to it on the
  boards beside a player's, and a swing landing on it counts as damage received. Do not add merc filters to the boards.
  `HasIndependentIdentity` reads EVERY claim rather than the winner, which is why R6 must not restate an NPC sentence under
  a Merc verdict. The ledger refuses `R27-` (`RememberedRules`): a shipped table restates itself every start. See
  docs/DesignNotes.md → "The bot table in `data/mercs.txt`".
- **A summon that names its master is Pet at `PetLeaderStrength`**: ``X says, 'My leader is Y.'`` is captured on the Core ingest path
  (`EvPetLeader`) and decided by `R5-leader` — master corroborated at Medium, pair interval at `PetLeaderStrength`, comma-guard on the owner
  text, and R24's law that a person is not a summon. Sightings are collected, then evaluated after direct evidence, frames
  and the merc table; guarded claims are recomputed on each fresh timeline, never replayed unconditionally. Ownership
  follows successive confessions in log time. `ChatDB` still maintains the archive and registry pet map; its registry
  writes reach classification as weak seeds, never as a replacement for the captured sentence.
- **The `Targeted (NPC)` frame owns its rung** (`TargetedNpcStrength`, 65): above every behaviour claim, below the bot table.
  Never move it onto `Strong` — thirteen claims sit there and a tie settles on stage order, not on the rule book. Numbers:
  docs/DesignNotes.md → "A summon's own sentence about its master", "The NPC frame gets its own rung: 65".
- **Frenzy claims a class, never a person**; classes are time-windowed (`GetPlayerClass(name, t)`), low-confidence flips need
  `LowConfidenceThreshold` sightings, and headless class writes need the `App.xaml.cs` host hook.
- **Memory lanes**: `identity-priors.txt` holds rule verdicts *and* the saved-roster lane (players.txt has **no writer**;
  its one-time import runs per folder gated on `HasRosterRows`, stamps nothing, and leaves the file alone). `petmapping.txt`
  is a read-only feed into the ledger's Owner lane. **A load is not a sighting** (`init: true`, stamps carried verbatim);
  every stamp is .NET-epoch seconds (`DateUtil.ToDotNetSeconds`); staleness runs on `PlayerRegistry.StaleDays`.
- **Take-back and no veto**: `ClassificationCommands` is the whole vocabulary — `ApplyVerdict` (FORGETS the ledger row and all
  registry claims, then asserts at Manual) and `Recalculate(name)` (the Names pane's take-back button — `Solid_History`, since
  `Solid_Calculator` was the same glyph four summary panes use for OPTIONS: forget + Unknown verdict + `ForgetDefaultClass`). Class is a
  separate lane: kind verdicts never touch it. **The Identity Table shows the SAVED class first** (`GetAssignedOrLastKnownPlayerClass`), because
  that is the column an operator writes; boards keep reading `GetPlayerClass(name, t)`, which stays time-correct with the saved word as fallback
  only. Capture-first order made an accepted pick invisible on exactly the rows whose class pencil shows (a Player row that cast something):
  "i can change type but not class", with `identity cell: class of X -> Y` in the log proving the write landed. The dropdown's blank entry is a
  **verb** (forget the saved class; the cell returns to what this log says), and `SetDefaultPlayerClass` answers whether the word was accepted so a
  refusal spends no derive pass. **The class door prints nothing on success** (operator: "i want the log quiet again") — the row shows the word, so a
  session does not need a line to prove a click landed; refusals stay Debug. There is **no** "assert Unknown" entry in any dropdown and no permanent ban mechanism;
  reverting restores the rules' own answer. Ownership writes go through `PetAssignment.Assign` (and ask for a full pass), never into a file. Explicit owners live with the manual
  verdict and replay as ownership intervals at Certain, above leader evidence; automatic registry updates cannot replace them.
  Charm windows retain their temporary ownership and side flips. Remembered pairs remain weaker.
  **A take-back keeps its row** (2026-11): `Recalculate` notes the name in `TakenBackNames` and `ClassificationReport.Build` lists it as its
  LAST source — `Kind = Unknown`, `Row.Reason = TakenBackNames.Word` (cell *Taken Back*, hover *Claim Taken Back*) — because a verb whose
  result is that its subject vanishes out of the window the click happened in reads as a delete. Display state only: it claims nothing, asks
  the timeline first so a placed name keeps its own rule word, accumulates per name, and clears when the session dies. `ApplyVerdict(name,
  Unknown)` is a different gesture and stamps nothing (`RecalculateIdentityTest`).
- **Words live in `IdentityVocabulary`**, coverage asserted in both directions: cell words ≤ 18 chars, static tooltip clauses
  ≤ 28, hover head line exactly one clause plus capped extra lines ranked by `ClaimRanks`, Title Case, the app's own nouns only
  (Player/Pet/Mercenary/NPC/Spell — never "monster", "mob", "our"). **No surface names a file.** An unplaced row answers
  *Not Placed* / **Nothing Identified It**; an unmapped code echoes itself rather than being guessed. Direction words exist only
  for Spell rows, decided from final verdicts.

- **A name that spells its summon word has no row.** `` `s pet|warder|ward|familiar|mount`` is Pet by that spelling and R5 reads the owner
  out of the same string, so `NamesTableView.IsListed` keeps such names out of the Identity Table at the one census→row door —
  **display only** (no verdict, board number, ledger entry or digest reads it). An operator verdict on such a name always comes back; the
  owner row and any custom-named pet never left. Spell-effect rows have no pencil but keep their row: "cannot be edited" ≠ "not worth a row".
  **An eye is hidden conditionally**: `Eye of <name>` has no row only while `<name>` reads Player in the same census, and returns on the next
  census when it stops reading that way (NPC/Pet/Merc/Unknown/absent all keep it; the refused three are creatures). `NamesTableView.Universe`
  owns both halves — one door, because the eye rule needs other rows' kinds.

## Panes and UI
- **A cell editor lives IN the cell.** Never open a `Popup` yourself for an interactive pick: mouse capture kills the pick.
  `NameRow.EditingColumn` shows a `ComboBox` in the cell template; bracket programmatic preselects in `_suppressSelection`;
  close the drop-down before clearing the editor flag; end every edit path releasing the census hold exactly once.
- **A census does not land while a cell editor is open** (`EditorHold`, counting, newest-held-wins, `Abandon()` on hide or
  capture change), and **a repaint is an ask, not a call** (`CensusRepaint`: busy ⇒ delayed not dropped, coalesced,
  `Invalidate()` marks older censuses unpaintable, the run that pays clears the debt).
- **XAML-fired handlers guard the PANE**, not the sender: gate on what the body reads (`dataGrid?.View != null`, or a
  `_paneReady` flag set on the constructor's last line) because fields are not all wired during `InitializeComponent`.
- **A pane built during MainWindow's own `InitializeComponent` cannot read a theme width** (`ThemeConfig.Current*Width` are
  assigned later): apply at `Loaded`, follow `EventsThemeChanged`, detach on `Unloaded`; a constructor read is only valid for
  lazily opened windows.
- **Only a question moves a paged table to its selection.** An ordinary census clamps to an existing page and otherwise leaves the
  reader where they walked (`NamesTableView.DecidePage(..., followSelection)`); following on every build reads as the table moving out
  from under the operator. And **a readout of vendored control state refreshes on that control's event**, not only on our publish — a
  page number or range that only a build restamps is wrong one click later.
- **Nothing on a worker thread may touch a DependencyObject**: UI values enter a board build as plain data captured on the UI
  thread (`_fightPane`, `tankingDamageType` read with `Volatile`), and optional work runs *after* the builders under its own try.
- **"No rows to show" is an empty collection, never null** (2026-11): the panes hand back `SummaryTable.NoResultsList` from `ClearData`
  and from a build with no NPCs/no data. A null `ItemsSource` is SfDataGrid's word for "the data has not arrived" and it answers with an
  uncontrollable spinner (operator: "the datagrid itself puts a busy icon in the center … it wasnt happening before this branch"). A build
  **in progress** hands back nothing at all: it keeps its rows and changes only its title, because the previous board is milliseconds wrong
  rather than absent. The **one** surviving null is Damage Summary's group re-slice, where assigning null *before* the grouped list exists
  makes the tree grid see a change: a control workaround, not a state, and do not "clean it up". Related law unchanged: no pane asks its grid
  whether an answer exists — those guards read `CurrentStats`.
- **A busy state is earned** (`DeferredBusyState`: arm on STARTED, show only if still running after `ShowAfterMs` (150 ms); every event
  cancels first; the paths that legitimately blank a surface cancel explicitly). Where work blocks the UI thread, `await
  Dispatcher.Yield(DispatcherPriority.Render)`.
- **A checkbox cannot tell a click from a load**: "unsaved?" compares the model against the last saved row (see
  `TriggersView.SlidingResetUnsaved`, `TriggerPropertyGridAdapter.Coalesce`); never mark dirty from a raw widget event.
- **Docking**: an auto-hidden pane's declared `SideInDockedMode` decides its show state (`SyncFusionUtil.ShowStateFor`), and a
  menu item shows/hides — it never relocates. Markup loses to `dockSite.xml`, so moving a pane needs a one-time migration
  beside the standing fixups. **A retired window leaves a hidden name-only stub** (a saved layout naming a dead window wipes
  the operator's arrangement) and its registry events go with it. The identity strip has one width, asked of the grid
  (`NamesTable.DesiredPaneWidth()`), fed by `ThemeConfig`.
- **No window may keep its own copy of identity state**, and **no window holds a `DeriveEngine` past its session** — tag state
  with `DeriveEngine.SessionId`; a `Dispose`d engine keeps every fact table of the closed log.
- **Style state goes in `Application.Current.Resources`**, never a window's own `.Resources`: a reader holds a key, a
  publisher overwrites it, a theme change repaints everybody. Key names belong to the writing pane (`DamageOverlay…`, `EQ…`, runtime-built `TimerBar…`/`TextOverlay…`); two
  writers on one key is legal only as *`ThemeConfig` default + owning pane's user value*, and **a colour travels as a key, never a `Brush`**. What keeps the meter's five global
  keys safe is one overlay alive plus every constructor republishing all five. See docs/DesignNotes.md → "Style state lives in the application resource dictionary".

## Fight list, boards, charts
- **A row is one life**: `FightProjection.EngagementGapS = 30 s` for both lists; duration counts seconds inclusively
  (`Math.Max(1, Last - Begin + 1)`, matching `TimeSegment.Total`); a death closes only a row that was alive at `dt`; an empty
  window prints nothing rather than a fake zero. A list that never fills is diagnosed by which of `capture: started` /
  `derive: first pass` is missing (both Debug; run with `Debug=True`).
- **The dials change visibility, never groups**: `_allRows` holds the complete display list; `_rows` is its visible projection, sharing fight-row
  instances (`ShownRows`). With Tanking off, adjacent dividers collapse for display only and edge dividers disappear; no new boundary is invented.
  `View.Filter` stays empty. `GroupSectionSelect.VisibleMembers` finds boundaries BEFORE filtering, then takes visible
  fights only. Range selects index `_rows` only while unsorted; search walks the grid's sorted view and resolves the matched object when scrolling.
  Restore selection by row instance (sorted too), and ask as `BoardReason.DialChange` on a toggle. See `docs/DesignNotes.md` →
  "The fight list dials filter our rows, not the grid".
- **The fight list moves its own viewport once**: one reveal per capture, owed when the capture opens and paid after the initial read and parser drain
  (`FightListReveal`: `Arm` per capture, `ReadFinished` from `EventsLogLoadingComplete`, `TryPay` asked by both doors) — not at the first snapshot,
  because a big file hands over rows mid-read. **No attention tests**: the pointer and the pane's visibility are not conditions (a list behind another
  tab gets scrolled and opens at the bottom). A one-row answer spends the reveal without scrolling; an empty grid keeps it. Live growth never scrolls,
  and after the reveal only a search does. **The control must not move it either**: `fightGrid` carries
  `LiveDataUpdateMode=AllowDataShaping` + `CanMaintainScrollPosition` — Syncfusion's default regenerates its view when the bound collection
  changes, and a regenerated view sits at row zero, so a source Add threw the viewport away. See `docs/DesignNotes.md` → "The fight list moves its own
  viewport once". Group gestures act on the row the pointer opened the menu on and **un-select never toggles** (an id the grid no longer has
  clears silently). **Select Group replaces the selection; only Ctrl/Shift on the press that opened the menu makes it add**
  (`GroupSectionSelect.SelectedAfterGesture`, `_rightPressAdds`) — the modifier is read off the PRESS, never at the click, because a
  keyboard-opened menu carries Shift in its own keystroke and `GridPreviewKeyDown` ends both memories. Items read `_menuAdds`, copied at
  `ContextMenuOpening`; **the close may not clear the mode** — Closing-vs-Click order is not ours to assume. See `docs/DesignNotes.md` →
  "Select Group stands alone".
- **The right press is a question, not a selection**: SfDataGrid treats *any* button's press as selection input — Extended mode
  without Ctrl replaces the whole selection with the pressed row before the menu exists (33.1.49, no button guard on the press path).
  `FightTable` remembers `SelectedItems` at `PreviewMouseRightButtonDown` (it tunnels ahead of the control) and puts it back at
  `ContextMenuOpening`, before any enable-check, gesture or board reads what survived; a Ctrl/Shift press IS the operator editing the
  selection and passes through (`_rightPressSelection`, and it stamps `_rightPressAdds` for the group gesture the menu will offer).
  **FightTable is the only grid that guards this** (operator's call): the protection
  pays where rebuilding a selection costs minutes (Select All over a session, group gestures); every other Extended grid keeps the control's
  default right-click-selects semantics because its selections are cheap to rebuild — do not generalize the guard.
- **One announce per gesture** (`SelectionSettle` + one DispatcherTimer at 600 ms; `MenuOpen` via
  `ContextOpening/ContextClosed`; `ButtonHeld` for *both* mouse buttons plus capture loss). `AnnounceSelection` is the single
  door for the boards on the pass-driven reasons, deduped by (ids, content stamp) — **but the first answer of a capture always
  goes out** (`_announcedOnce`): an empty selection and a fresh pane are otherwise identical to arithmetic.
- **A refresh answers for itself; only a machine's refresh may decline** (`UnaskedRefresh`: a hand's gesture builds at any
  size; `ContentMoved`/`RowEdited`/`SnapshotSwap` are priced against wall time since the last accepted unasked rebuild and log
  one Debug line per deferral episode; a decline records nothing; `OweGesture` is a single slot consumed as `Manual`, cleared on
  capture change). Never decline a click.
- **One board build in flight, newest question wins, identical inputs dropped** (`SummaryBuildGate`): the key is every builder
  input including `DeriveEngine.SessionId`; never wrap `_summaryGate.Request(...)` in another `Task.Run`; a throwing build
  returns the gate to idle; a build whose session was disposed returns before painting.
- **Boards refresh on CLASSIFICATION, not on arriving damage** (`IdentityWatch`, scoped to names on screen), and every door
  into the boards names itself: `GenerateStatsOptions.Source` carries the caller's own words (a null source prints
  **UNLABELLED** and warns), `StatsBuildTrace` numbers each build process-wide and reports per-stage ms + allocated bytes, and
  nesting on one thread is not overlap (builders wrap bodies in try/finally traced wrappers).
- **Log levels**: the per-build/per-ask trace class is Debug (a player's log carries none of it without `Debug=True`); Info is
  for a thing a person did or something broke, including deliberate identity-kind and ownership writes. Class picks stay quiet.
- **Build overlap is Debug telemetry, not a warning**: independent meter/summary work may legitimately run together. An episode runs
  from the first colliding start until every board is quiet; its opening and aggregate closing reports are Debug-only. Counters
  (`StatsBuildTrace.OverlapBuilds`) still rise with Debug off, and each build keeps its diagnostic detail. An unlabelled caller still
  warns; real failures remain Error. Never serialize legitimate parallel work merely to silence a trace.
- **A per-line `catch` caps its own voice** (`RepeatCap.SpeaksOnce`, keyed on site + exception type): the first sighting prints with the evidence
  that makes it fixable — `RepeatCap.Clip(lineData.Action)` — and repeats only raise `Silenced`. No cooldown on this one (a parse fault has no quiet
  moment); a fixable-mid-session config state uses the cooldown form `TriggerOverlayManager.ShouldWarnNow` instead.
- **A cancellation is not a failure**: a render/tick loop whose awaited dispatcher task comes back cancelled because its window closed
  ends at Debug with no stack (the `finally` that clears its running flag is what guarantees recovery); keep `Log.Warn(…, ex)` for the
  exception arms that actually mean something broke.
- **Three boards, three workers above `BoardFanout.MinOutcomes = 50_000`**: each worker re-asks that its capture is open,
  carries its own try/catch, `RunParallel` waits for all, worker count stays three, and a build never adds to a `TimeRange` it
  adopted. Quote end-to-end ratios, never the build wall.
- **A window is searched, never walked**: `TimeRange` keeps spans sorted/disjoint and answers `Contains`; heal rows ascend and
  the join is walked with a cursor (`IHealFactTable.AscendingTime` is the precondition; an unordered store pays a full scan).
- **A record walk hands out ONE `DataPoint`**; consumers aggregate in their own loop and retain nothing (no LINQ over a walk).
  Identity questions are per-name and memoized per fresh walk; composed row keys are memoized; `SubStatIndex` mirrors the
  published `Key` (`CreateRecordKey`, and a null key lives in `NoName`), and its pair lane is an accelerator only.
- **A histogram is counted when the chart asks, never during a build** (`Attempt.RecordHitTotal` → materialize on first read,
  release the raw list; the materialized dictionary is assign-once; no board build may read it). Scoped builds (the overlay meter,
  ~1 Hz) set `GenerateStatsOptions.CollectHitTotals = false` — their rows have no chart, so they keep no raw amounts at all.
- **A chart event names the build behind it and a repeat question is dropped**: `DataPointEvent.DataGeneration` + full
  question compare after `AutoSelectViewOption`; `-1` means "walk it"; a build always restamps; the record filter belongs to the
  view option's `ShouldSkipRecord`.
- **Materialized rows continue**: `FightFactIndex.SummaryFightFor` resumes from the cached counts (ordinal prefix is the proof,
  never a content hash), a published `Fight` is never mutated (growth returns a new Fight sharing closed blocks, cloning each
  direction's tail), and everything accumulated continues by cloning keys rather than records. A per-name board *cache* was
  built, measured and reverted — don't re-add it; the standing targets are block adoption, per-record dictionary probes, and
  materialize-before-accumulate peaks.
- **A detailed export freezes its question before writing**: selected fact membership, union of lifetimes, stream prefixes,
  timeline and class histories. Ownership and class are asked at each record's log time, never at positive infinity or from
  the latest persona. All heals is the authoritative captured-heal sheet; local-player tabs are views. Seq is not a source
  line number. The contract and reconciliation live in docs/DesignNotes.md → "The detailed export is an Excel workbook, written by hand".
- **An NPC's health is estimated, never stated**: `NpcCombatStats` subtracts observed healing from received damage and
  POOLS concurrent same-name lives, then averages readings from the life-weighted **upper median** through its cap.
  An even split prefers the higher reading (`AnEvenSplitDoesNotRejectTheHigherReadingAsOverkill`); low or high damage
  alone proves neither a wounded pull nor overkill. Selection keeps the full pool context; an unfinished member invalidates
  its pool even when unselected. Unknown HP stays nullable and displays blank, never zero. Zone comes from `ZoneRecord` intervals (`NpcZoneTimeline`), including literal unnamed-area
  boundaries. Display one row per zone name + NPC across visits; keep visit boundaries only for HP pool pricing. Melee reads the index's tanking ordinals rather than re-asking side. A completed read owes a refresh until
  a current answer covering its fact watermark is published (`NpcStatsRefresh`), even in All Fights mode. Selected Fights
  follows settled selection announcements; builds are single-flight and newest-question-wins. See
  docs/DesignNotes.md → "NPC health is estimated from killed lives, and concurrent names pool".
- **The heal board's door is a record seam**: `GenerateStatsOptions.Heals` from `HealSummarySource.Materialize`, with
  `null` = whole capture (read through `HealRecordSource`) and an empty list = "there was none"; the list must be time-ascending
  and `OverTotal` verbatim.
- **Clear All is a monitor re-open** (`OpenLogFile(CurrentLogFile, 0)`), because a projection can be unloaded, never deleted;
  identity memory survives it (it does not register with `LifecycleManager`). `CombatEvents.ActiveDataCleared` has exactly one
  raiser: `LifecycleManager.Clear`.
- **A repaint belongs to the capture that is open**: every subscriber checks `DerivedSnapshot.SessionId` before painting, and a
  disposed engine stops raising. `FightTable.ClearForNewCapture` runs on both sides of `ActiveChanged`.

## Damage meter
- **Its numeric columns are a closed set**: `MeterColumns` (Core) carries the rendered cell, header word, tooltip, settings key and missing-key default of
  `% / Damage / DPS / RDPS / SDPS`; **hiding means the column's WIDTH becomes zero** (a collapsed text inside a fixed-width cell still reserves the cell), `Sec` has no switch
  and no key, and tanking shares both the switches and the words.
- **Three rates, three clocks**: DPS divides by this name's active seconds, RDPS by the latest six logged seconds, SDPS by the raid's span (`CalculateRates(row, raid, null)`,
  the same call the summaries' SDPS column uses). An SDPS that reads like DPS on a late joiner is wrong; the raid/title row prints its DPS twice by definition, since the raid
  over its own span is its average. See docs/DesignNotes.md → "Three rates, three denominators". Columns are presentation only — no flag reaches `MeterFactInput`, the lifecycle question, totals,
  ranking or Copy Parse, and RDPS keeps being calculated while its column is off, so showing it asks for no warm-up. One `MeterColumnLayout` feeds header and rows
  together. See docs/DesignNotes.md → "Damage meter column switches: hiding one reserves no width".
- **Meter settings have ONE reader**: `DamageMeterConfigState.Load()` judges every key and range and the overlay constructor opens from it rather than parsing keys
  itself (its own copy once read `OverlayEnableCritRate` with no 0..3 clamp, so the meter and its Setup panel disagreed). Likewise `MeterColumns.FromSwitches` is the only
  check→mask fold — the ini read and the picker's checkboxes both go through it. **Every column key is `OverlayShow<What>Column`**, every one of them; `OverlayShowingDps` is a
  different switch (which panel is open) and may not be reused for a column. `%`'s shipped `OverlayShowDamagePercent` is NOT read any more — accepted breaking change, the column
  comes back at its default and `ConfigUtil.Save()` retires the line; no compatibility read, no migration.
- **Which panels the meter has is one key (`OverlayMeterPanels`, Core `MeterPanels`) and it answers two questions**: which tabs exist, and
  **which activity may open the window or keep it up** — a lane the operator does not watch cannot pop the overlay or hold it on screen.
  Panels are earned per fact (`MeterActivityIndex.AcceptsPending` shares projection's `CombatAnchor` and `CombatTarget`: `RaidSide` ⇒ Tanking,
  filter-allowed `AtOwner` ⇒ Damage, `Neither` ⇒ nothing; incoming stays exempt from the exclusions). Not incoming is not proof of output:
  uncredited charm combat may renew neither receipts nor pending continuity. Panels are intersected **at read time**
  (`ForMode(mode, panels)`, `MeterArrivals.Observed(panels)`), so widening the choice is a read rather than a rescan. **Never none**:
  `LoadPanels()` folds junk to Both and no surface offers none. Hiding is display-only for numbers — both
  directions keep computing, so boards and export are untouched and coming back needs no warm-up; Copy Parse copies the tab you are on, which is
  the same half that is drawn. **Three questions, three doors**: the TAB PAIR comes from the setting alone, WHAT IS DRAWN is the tab that was picked (`DrawsDamagePanel`) — nothing may move the operator to the
  other half because it has data — and the WINDOW exists while at least one ENABLED half has a row (`AnyPanelHasEntries`), with a busy hidden
  half nudging its tab (`SetTabAttention`, never a board switch; timing in DesignNotes); an entry is any listed row (player, `X +Pets`,
  mercenary, Reverse DS) counted **before the class filter** (`HasRowEntries` — a lens may not delete the window, only an empty lane does, while
  the bars and the nudge do obey the filter), and rows cannot time a close — only the
  receipts can. A meter that opens itself stays transparent until a paint has a row (`RevealOnFirstContent`); one opened from the menu appears at once. See docs/DesignNotes.md → "Which panels the meter shows decides what may wake it and what is worth displaying".
- **The meter's per-cell tables refuse an unnamed cell**: `MeterColumnLayout`'s width-preset and inset switches name every `MeterSlot` and throw on one they do not,
  while `MeterColumnLayoutTest` pins the drawn block to exactly those cells — a new column arrives with preset, inset, header word and expectations in one change. An
  unreadable **font size** still lays out like the ceiling: a bad ini value reaches players, an unmapped enum member does not.
- **Companion placement is desktop pixels in `MeterPanelPlacement`** (`PlaceBesideStage`, `FollowWidth`) — pure functions, headless-tested; the Setup panel never reads
  `SystemParameters.WorkArea` (primary monitor, in DIPs) and never mixes a DIP size into a pixel boundary. A failed native read or move is one WARN and a panel that sits
  still; it does not throw out of a move/size handler, and following attaches even when the opening dock could not read the stage.

## FCT overlay
- **Vocabulary closed**: region schemes `Bands`/`ByType`, styles `Freeze`/`Fountain`/`Spray`/`Arc` (+ `Straight`), and
  `FctArcBend` = `out|left|right` (junk ⇒ `out`). A new word arrives with a settings entry, a panel item, and tests.
- **A leftward lean turns its rows around** (`HangRight` swaps extents, flips `ArcedX`, puts the glyph outside), stamped at spawn
  and in `SpineFor`; only an arc in split changes anything. Assert a lean's **depth**, not its sign. `LabelDemands` reserves a
  seated label's floor before any name exists; `FitSource` cuts names against what the lean leaves.
- The timer overlay's lifecycle rules live in Core (`TimerLifecycle.ClampDuration`, refusals at the door, `ReapForgottenRows`,
  render flag cleared in a `finally`); keep `EQLogParser.Test/src/util/TimerLifecycleTest.cs` green rather than moving math back
  into the window.

## Nullable and misc
- **Opening `#nullable enable annotations` in an `EQLogParser.Core` file is public-visible** (Core builds `Nullable=disable`,
  both test assemblies `enable`): annotate narrowly, or declare without `?`.
- **Namespaces stay flat**: the app and Core compile everything into `namespace EQLogParser`; folders say what something is.
- **The fight pane shows no status text at all**; failures reach `eqlogparser.log`, triage by `grep -E "board ask|stats build"`,
  and `grep -c "Derived damage summary error"` is the first question when a board looks stale (a swallowed exception froze every
  grid once — a field a dictionary keys on must be non-null at BOTH ends when stored data can be old).
- **Nothing may escape a thread that has no net**: a timer callback, a work item or a context-less `async void` fault reaches
  `AppDomain.UnhandledException` with `IsTerminating`, which ends the process — hold it at `ThreadBoundary.Guard`/`Note` (Error once per site+kind through
  `RepeatCap`, counted after that; per subscriber for an event fan-out, so one window's handler cannot starve the others). The three App nets set
  `Handled`/`SetObserved` **before** reporting and send a reporting failure to Trace. A cosmetic native refusal (`SetWindowTopMost`, `SetWindowLong`) keeps the
  window as it was with one Warn per error code instead of throwing into a handler. See docs/DesignNotes.md →
  "Nothing escapes a thread that has no net, and a fault speaks once".
- **Releases**: when touching `sign.cmd` or `EQLogParserInstall/*.iss`, read `docs/ReleaseChecklist.md`. That file is the
  release path only — it holds no per-feature test steps and must not start again.

## Post-Implementation Checklist
- Zero-warning solution build command above prints `0`; nothing was suppressed; any file annotating with `string?`/`T?` opens
  with `#nullable enable annotations`.
- Method visibility ordering: public → internal → private.
- Pattern matching: `is not T` / `is T var`, never `as T` + null check.
- No leftover or unnecessary `using` statements.

## Agent Behaviour
- **Ask for clarification** when a requirement is ambiguous.
- **Syncfusion questions**: look under `syncfusion-wpf` first.
- **Never use Claude/Anthropic models or external VLM services** — vision work uses `read` and local tools.

## Never Touch
- `BackupUtil`
- `MaterialDarkCustom`
