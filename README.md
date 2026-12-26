# Strat Journal

A library of Celeste strats that you can watch in-game, with notes and indicators drawn on the
screen as they play.

![A strat being viewed from the Strat Journal menu](.github/playback.webp)

## Contents

Strats can be found in the Strat Journal on the home menu. A Strat Journal entry is effectively a CelesteTAS file with annotations in the 
comments that help explain and illustrate the information needed to perform an in-game sequence, and this mod's job is to search and view these entries. 
The [strats repository](https://github.com/WonderGinger/StratJournal-Strats) explains how to write and submit one.

Currently this journal is only filled with a select few strats but my hope is that the Celeste community will help to contribute additions and 
work to fill it out. 

When a new (or old, of course) strat is added, there will be no need to update your copy of this mod.

## Playback Controls

There is a playback bar when viewing a strat playback. The controls default to your existing menu keys:

| Control | Starts as |
|---|---|
| Play / Pause | Confirm |
| Frame Forward, Frame Back | Menu Right, Menu Left |
| Faster, Slower (down to 1/8 speed) | Menu Up, Menu Down |
| Restart | Journal |
| Stop Watching | Cancel |
| Play From Here | SpeedrunTool's Save State |

- **Play From Here** makes a SpeedrunTool savestate on the frame you're looking at and gives you
  control
- **Auto timing:** some strats slow down or pause by themselves at the important parts. That stops as
  soon as you pause or change the speed yourself. Tick **Auto timing** to turn it back on.
- **Frame Checker's boxes:** some strats show where Madeline ends up for each frame of a window.
  Click a box to watch the strat with that variation instead.

## AI use disclosure

I have a similar sentiment towards and experience with AI as Marlin, and I think he put things well in his AI usage disclosure for the Climb Trials mod on GameBanana: [https://gamebanana.com/mods/738178](https://gamebanana.com/mods/738178)
I'm a professional firmware engineer and AI tools are something I have been gaining experience with since 2025. I take a lot of care to wield this tool responsibly.

- AI was used for, to various degrees: writing most of the code, tests / validation tooling, code review
- AI was not used for: creative design, in-game text, all strat content within the mod (TAS, images, explanation, etc)

