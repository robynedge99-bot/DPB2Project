# Official DPB2 Developer Guides (`dreampoebot.com/developers/learn` - `DPB2 0.4.5.103`)

> Offline archive of all **17 official DreamPoeBot2 (DPB2) developer guides**, code checkpoints, and execution contracts reviewed `2026-10-30` (`DPB2 0.4.5.103`).
> Companion source projects are located in [`dpb2-academy-starter/`](../dpb2-academy-starter/README.md).

## Table of Contents

1. [**Build a nearby-enemy alert, one small step at a time** (first-automation)](#1-first-automation) - *Start here · 5 short steps · allow 30–45 min after setup*
2. [**Choose your path: first project, labs or FollowBot** (start)](#2-start) - *Start here · 5 min read*
3. [**Who calls what? The DPB execution model** (lifecycle)](#3-lifecycle) - *Start here · 8 min read*
4. [**Use the API reference without getting lost** (reading-the-api)](#4-reading-the-api) - *Start here · 7 min read*
5. [**Setup & loading lab: the area-observer plugin** (first-plugin)](#5-first-plugin) - *Independent labs · 15–25 min exercise*
6. [**Build a plugin that does useful work** (plugin)](#6-plugin) - *Independent labs · 15 min exercise*
7. [**Add settings and a simple configuration panel** (settings)](#7-settings) - *Build something · 20 min exercise*
8. [**Build a routine: select a target, then request a skill** (routine)](#8-routine) - *Build something · 20–30 min exercise*
9. [**Build a mover: plan a path and verify progress** (mover)](#9-mover) - *Build something · 20–30 min exercise*
10. [**Build FollowBot · 1. Own the session** (bot)](#10-bot) - *Build FollowBot · 3 read-only checkpoints · build at your pace*
11. [**Build FollowBot · 2. Tasks and plugin integration** (tasks)](#11-tasks) - *Build FollowBot · Read-only tasks, then plugin integration*
12. [**Build FollowBot · 3. Find and follow the leader** (followbot)](#12-followbot) - *Build FollowBot · Movement milestone · validate one step at a time*
13. [**The action workshop: one command, explicit opt-in** (actions)](#13-actions) - *Put it together · 20 min exercise*
14. [**Practical recipes: state, objects, inventory and skills** (recipes)](#14-recipes) - *Put it together · Pick a 5–10 min recipe*
15. [**Something does not work: find the failing boundary** (debugging)](#15-debugging) - *Keep it working · Use the matching symptom*
16. [**DPB1 and DPB2: keep the shared idea, respect the contract** (compatibility)](#16-compatibility) - *Keep it working · 7 min read*
17. [**Package an extension somebody else can use** (publishing)](#17-publishing) - *Keep it working · 10 min checklist*

---

## 1. first-automation
### Build a nearby-enemy alert, one small step at a time
- **Track / Duration**: Start here · 5 short steps · allow 30–45 min after setup
- **Source URL**: https://dreampoebot.com/developers/learn/first-automation?product=dpb2
- **Summary**: Turn a simple idea into a useful plugin: count nearby enemies, alert at your threshold, avoid repeats and save your choices.
- **Outcome**: You have one read-only plugin you understand and can change. You can observe game state, make a decision, remember the previous result and expose settings — without first writing a bot.

### In this lesson

---

## 2. start
### Choose your path: first project, labs or FollowBot
- **Track / Duration**: Start here · 5 min read
- **Source URL**: https://dreampoebot.com/developers/learn/start?product=dpb2
- **Summary**: Choose a guided first plugin, an independent API lab or the three-part FollowBot walkthrough. You can always go straight to the API reference.
- **Outcome**: You know which project to build, which client to reference and what to do next. You do not need to learn the entire API first.

### In this lesson

---

## 3. lifecycle
### Who calls what? The DPB execution model
- **Track / Duration**: Start here · 8 min read
- **Source URL**: https://dreampoebot.com/developers/learn/lifecycle?product=dpb2
- **Summary**: Understand initialization, enabling, ticking and asynchronous work before adding behavior.
- **Outcome**: You can explain why a method runs, where game reads belong, and who must stop or dispose work.

### In this lesson

---

## 4. reading-the-api
### Use the API reference without getting lost
- **Track / Duration**: Start here · 7 min read
- **Source URL**: https://dreampoebot.com/developers/learn/reading-the-api?product=dpb2
- **Summary**: Go from a concrete question to the right type, member, overload and related guide.
- **Outcome**: You can read a reference entry as a practical contract instead of a list of unfamiliar names.

### In this lesson

---

## 5. first-plugin
### Setup & loading lab: the area-observer plugin
- **Track / Duration**: Independent labs · 15–25 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/first-plugin?product=dpb2
- **Summary**: An independent build-and-load exercise with AcademyObserver and a supplied read-only host. Skip repeated setup if you already completed the nearby-alert project.
- **Outcome**: AcademyObserver appears in DPB and reports the current area while AcademyBot runs. Then you change the log text and verify your rebuilt DLL.

### In this lesson

---

## 6. plugin
### Build a plugin that does useful work
- **Track / Duration**: Independent labs · 15 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/plugin?product=dpb2
- **Summary**: Extend the independent area-observer lab with lifecycle callbacks and messages. For a first guided project, use the nearby-enemy alert.
- **Outcome**: You can extend a working plugin, choose optional interfaces and verify that it is actually being ticked.

### In this lesson

---

## 7. settings
### Add settings and a simple configuration panel
- **Track / Duration**: Build something · 20 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/settings?product=dpb2
- **Summary**: Persist a bounded setting, bind WPF controls and clean up event subscriptions.
- **Outcome**: A user can change the log prefix and interval, save them and reload the same values on the next client start.

### In this lesson

---

## 8. routine
### Build a routine: select a target, then request a skill
- **Track / Duration**: Build something · 20–30 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/routine?product=dpb2
- **Summary**: Separate target selection from action and make the bot/routine agreement explicit.
- **Outcome**: You can choose an eligible target, understand Logic IDs and submit one chosen skill with a checked result.

### In this lesson

---

## 9. mover
### Build a mover: plan a path and verify progress
- **Track / Duration**: Build something · 20–30 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/mover?product=dpb2
- **Summary**: Understand the product-specific path API, issue one walking request and avoid false success.
- **Outcome**: You can distinguish path found, request accepted, actual movement and arrival, and know which component owns retries.

### In this lesson

---

## 10. bot
### Build FollowBot · 1. Own the session
- **Track / Duration**: Build FollowBot · 3 read-only checkpoints · build at your pace
- **Source URL**: https://dreampoebot.com/developers/learn/bot?product=dpb2
- **Summary**: Create the host of a real, extensible follower. Learn the lifecycle before adding movement.
- **Outcome**: You can load your own IBot, start one cooperative loop, stop it cleanly and explain where plugins and tasks belong.

### In this lesson

---

## 11. tasks
### Build FollowBot · 2. Tasks and plugin integration
- **Track / Duration**: Build FollowBot · Read-only tasks, then plugin integration
- **Source URL**: https://dreampoebot.com/developers/learn/tasks?product=dpb2
- **Summary**: Keep the same bot: expose its task manager, choose priorities and let a plugin extend the run.
- **Outcome**: You can add a task to your follower, let a plugin insert work safely and explain how a handled result affects every lower-priority task.

### In this lesson

---

## 12. followbot
### Build FollowBot · 3. Find and follow the leader
- **Track / Duration**: Build FollowBot · Movement milestone · validate one step at a time
- **Source URL**: https://dreampoebot.com/developers/learn/followbot?product=dpb2
- **Summary**: Turn the task-driven host into a follower: identify the leader, keep a distance and verify actual movement.
- **Outcome**: You can implement a same-area FollowLeaderTask with a product-correct leader lookup, bounded movement, context reset and observable failure paths.

### In this lesson

---

## 13. actions
### The action workshop: one command, explicit opt-in
- **Track / Duration**: Put it together · 20 min exercise
- **Source URL**: https://dreampoebot.com/developers/learn/actions?product=dpb2
- **Summary**: Connect the bot, routine and mover with a bounded action workflow and visible result checks.
- **Outcome**: You can inspect a complete caller that validates intent, owns its input session, checks results and cleans up after a single attempt.

### In this lesson

---

## 14. recipes
### Practical recipes: state, objects, inventory and skills
- **Track / Duration**: Put it together · Pick a 5–10 min recipe
- **Source URL**: https://dreampoebot.com/developers/learn/recipes?product=dpb2
- **Summary**: Find a small, compiled example for a concrete question without starting a new project.
- **Outcome**: You can locate a working example, identify its execution context and follow links to extend it with related APIs.

### In this lesson

---

## 15. debugging
### Something does not work: find the failing boundary
- **Track / Duration**: Keep it working · Use the matching symptom
- **Source URL**: https://dreampoebot.com/developers/learn/debugging?product=dpb2
- **Summary**: A practical diagnostic ladder from the first compiler error to an action with no observed effect.
- **Outcome**: You can distinguish build, discovery, selection, execution and game-result failures, and collect a useful, anonymous report.

### In this lesson

---

## 16. compatibility
### DPB1 and DPB2: keep the shared idea, respect the contract
- **Track / Duration**: Keep it working · 7 min read
- **Source URL**: https://dreampoebot.com/developers/learn/compatibility?product=dpb2
- **Summary**: The important framework, reference and navigation differences in one place.
- **Outcome**: You can choose the correct build target and adapt a shared idea without assuming binary or API compatibility.

### In this lesson

---

## 17. publishing
### Package an extension somebody else can use
- **Track / Duration**: Keep it working · 10 min checklist
- **Source URL**: https://dreampoebot.com/developers/learn/publishing?product=dpb2
- **Summary**: Ship the right files with clear installation, version and test information.
- **Outcome**: Your package has a predictable folder layout and tells a user what it does, how to stop it and what was actually tested.

### In this lesson

---


