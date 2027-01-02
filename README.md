# Devil Daggers Trainer

A practice tool for [Devil Daggers](https://store.steampowered.com/app/422970/Devil_Daggers/) on Windows and Mac. It runs next to the Steam version of the game and adds practice arenas, an in-game timing bar and a coach that reads your runs.

## Setup on Windows

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for Windows (x64).
2. Download **DevilDaggersTrainer.zip** from [Releases](../../releases/latest).
3. Unzip it into a folder you'll keep, such as Documents. Your runs and settings are saved in that folder.
4. Open **Devil Daggers Trainer.exe**. If Windows says it protected your PC, click **More info** and then **Run anyway**.

The trainer finds the game through Steam by itself.

## Setup on a Mac

You need macOS 14 or newer and the Steam version of the game.

1. Download **DevilDaggersTrainer-osx-arm64.zip** from [Releases](../../releases/latest), or **DevilDaggersTrainer-osx-x64.zip** if your Mac has an Intel processor, and open it to get **Devil Daggers Trainer.app**.
2. Move it to Applications and open it. If macOS blocks it, go to **System Settings**, **Privacy & Security** and click **Open Anyway**.
3. Start the game. macOS asks for your password, because the trainer reads the game's memory. If you cancel, click **Allow access** in the trainer to be asked again.

macOS asks again from time to time. To stop that, run `sudo DevToolsSecurity -enable` in Terminal once. It lets every debugging tool on your Mac do this without asking, not just the trainer.

The trainer sits in the menu bar at the top of the screen instead of the system tray. Your runs and settings are in `~/Library/Application Support/Devil Daggers Trainer`. **Fill the screen** is only on Windows, because the overlay also shows above the game in full screen on a Mac.

## Using it

1. Pick a mode in the trainer's window.
2. Click **Start Devil Daggers**, or switch to the game if it's already open.
3. Restart your run to play the mode.

Pick **Normal game** to go back to the regular game. Closing the window keeps the trainer running in the system tray or menu bar, and you quit from there.

| Mode | What it's for |
| :-- | :-- |
| Shotgun practice | Shotgun release timing with a bar that shows when to let go |
| Homing release | Letting out an exact number of homing daggers |
| Gigapede scrapes | Waves of Gigapedes with a hand that stays level 3 or 4. You choose how many come at a time and the seconds between waves |
| Late start | Starting the normal game at a later second with what you'd hold by then without farming, with some gems farmed on top, or what your best run had |
| Replay my death | The 30 seconds before your last or best death |

In the normal game, **Show gems lost, eaten and farmed** counts them next to the game's gem counter. **Compare with my best run** shows how far ahead or behind your best you are in gems and homing, once you've played a normal run or watched your own leaderboard replay. You can turn each one on or off by itself.

**Farmed** counts the Skull IIs and IIIs you kill from each squid's second and later waves (regushes). Each kill counts once, even if you miss the gem or a spider eats it. The row appears once the trainer catches up with the live replay.

A late start begins with what spawns at that second and leaves out everything from before. You can save a start with its second, hand and gems and go back to it in one click.

In a late start, **Show gems lost** counts the gems that disappear and the ones spiders eat, from the start of the run until you die. They show in the same place and don't need a run to compare with.

**Show shotgun bar** puts the bar from shotgun practice in a late start, to work on your timing in a certain part of the game. You can switch it in the window or the tray menu, also during a run. Blind mode works there too. Rapid fire ends a streak but doesn't count as a miss.

Keep the coach open on a second screen to follow your Gigapedes while you play. Each one is a row of 50 segments, from the head to the tail. Gold is broken, and red is one you missed while you broke the ones around it. After the run it also shows which segments you miss most.

Click **Open coach** after a run to see what went wrong and how you compare with top runs. For normal runs it also shows how many gems you were ahead or behind your best run at every moment. A new best run is held up against the one it beat.

## What it changes

The trainer only writes one file in the game's folder, `mods\survival`, or `mods/survival` inside the game's app on a Mac, which holds the arena it installs. **Normal game** deletes it again. If another mod's arena is in that place, the trainer keeps a copy next to it first. It reads the game's memory but never changes it.

## Troubleshooting

**The shortcut still shows an old icon.** Quit the trainer from the system tray. Right-click the desktop shortcut and choose **Properties**, then **Shortcut**, **Change Icon** and **Browse**. Select **trainer-skull.ico** from the trainer's folder. If the taskbar pin is still wrong, unpin it, open the shortcut and pin the running trainer again.

**The trainer can't switch the arena on a Mac.** Allow it under **System Settings**, **Privacy & Security**, **App Management**.

**Not at your gaming PC?** Open **practice.html** in any browser to practice shotgun timing.

## Building from source

For Windows, with the .NET 10 SDK installed, run this from the repository folder.

```
dotnet publish overlay/src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o overlay/publish/DevilDaggersTrainer
```

The published folder includes the pages, artwork, font, icon and arenas. Keep them together. No font installation or internet connection is needed for the coach.

For a Mac, run this on one. It makes the app and a zip of it in `mac/publish`, for the kind of Mac you build on. Add `osx-x64` or `osx-arm64` to choose.

```
mac/build.sh
```

`dotnet run --file verify-mac.cs` checks the Mac version without the game.

A fan project, not made by the Devil Daggers developers.
