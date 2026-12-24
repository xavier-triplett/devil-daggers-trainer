# Devil Daggers Trainer

A practice tool for [Devil Daggers](https://store.steampowered.com/app/422970/Devil_Daggers/) on Windows. It runs next to the Steam version of the game and adds practice arenas, an in-game timing bar and a coach that reads your runs.

## Setup

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for Windows (x64).
2. Download **DevilDaggersTrainer.zip** from [Releases](../../releases/latest).
3. Unzip it into a folder you'll keep, such as Documents. Your runs and settings are saved in that folder.
4. Open **Devil Daggers Trainer.exe**. If Windows says it protected your PC, click **More info** and then **Run anyway**.

The trainer finds the game through Steam by itself.

## Using it

1. Pick a mode in the trainer's window.
2. Click **Start Devil Daggers**, or switch to the game if it's already open.
3. Restart your run to play the mode.

Pick **Normal game** to go back to the regular game. Closing the window keeps the trainer running in the system tray, and you quit from there.

| Mode | What it's for |
| :-- | :-- |
| Shotgun practice | Shotgun release timing with a bar that shows when to let go |
| Homing release | Letting out an exact number of homing daggers |
| Gigapede scrapes | A new Gigapede every 15 seconds, with a level 3 or 4 hand |
| Late start | Starting the normal game at a later second with what you'd hold by then without farming, with some gems farmed on top, or what your best run had |
| Replay my death | The 30 seconds before your last or best death |

In the normal game, **Compare with my best run** shows how many gems and homing you're ahead or behind next to the game's gem counter. It needs one normal run, or a look at your own replay on the leaderboard.

A late start begins with what spawns at that second and leaves out everything from before. You can save a start with its second, hand and gems and go back to it in one click.

In a late start, **Show gems lost** counts the gems that disappear and the ones spiders eat, from the start of the run until you die. They show in the same place and don't need a run to compare with.

Click **Open coach** after a run to see what went wrong and how you compare with top runs. For normal runs it also shows how many gems you were ahead or behind your best run at every moment. A new best run is held up against the one it beat.

## What it changes

The trainer only writes one file in the game's folder, `mods\survival`, which holds the arena it installs. **Normal game** deletes it again. If another mod's arena is in that place, the trainer keeps a copy next to it first. It reads the game's memory but never changes it.

## Troubleshooting

**The shortcut still shows an old icon.** Quit the trainer from the system tray. Right-click the desktop shortcut and choose **Properties**, then **Shortcut**, **Change Icon** and **Browse**. Select **trainer-skull.ico** from the trainer's folder. If the taskbar pin is still wrong, unpin it, open the shortcut and pin the running trainer again.

**Not at your gaming PC?** Open **practice.html** in any browser to practice shotgun timing.

## Building from source

With the .NET 10 SDK installed, run this from the repository folder.

```
dotnet publish overlay/src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o overlay/publish/DevilDaggersTrainer
```

The published folder includes the pages, artwork, font, icon and arenas. Keep them together. No font installation or internet connection is needed for the coach.

A fan project, not made by the Devil Daggers developers.
