// Makes the Devil Daggers practice arenas from the game's own arena. The floor never shrinks.
//   shotgun     no enemies, level 3 hand
//   gigapedes   a Gigapede every 15 seconds, level 4 hand, 1000 homing, floor the size it is at 480 seconds.
//               This is the scrape drill from the 1000 second guide by sotp.
//   homing      no enemies, level 4 hand, 100000 homing. For letting out an exact number of them.
//   sensitivity six Squid IIs that you leave alone, 3 seconds apart, level 3 hand. Each one lets out
//               11 skulls every 20 seconds, so there is always the same number to shoot. Then half an
//               hour of empty spawns, one a second, which the overlay turns into Squids when one dies.
// usage: node make-sandbox.cjs <devildaggers folder> <output folder>
const fs = require('fs'), path = require('path')
const [game, out] = process.argv.slice(2)
if (!game || !out) throw Error('usage: node make-sandbox.cjs <devildaggers folder> <output folder>')
const source = fs.readFileSync(path.join(game, 'dd', 'survival'))
if (source.readInt32LE(4) !== 9 || source.readInt32LE(28) !== 51) throw Error('unexpected arena format')
// Header, 51 x 51 floor tiles and the spawns header, copied from the game. Then 28 bytes for each spawn.
const spawnsAt = 36 + 51 * 51 * 4 + 40, gigapede = 5, squid2 = 1, nothing = -1   // the game starts the list over after the last one, so a long wait for nothing stops that
const widest = source.readFloatLE(12), shrinks = source.readFloatLE(16)
const firstSpawn = source.subarray(spawnsAt, spawnsAt + 28)
if (firstSpawn.readInt32LE(0) !== 0 || firstSpawn.readFloatLE(4) !== 3) throw Error('the first spawn should be a Squid I at 3 seconds')

function arena({ hand, gems = 0, size = widest, spawns: list = [] }) {
  const base = Buffer.from(source.subarray(0, spawnsAt))
  base.writeInt32LE(6, 0)                             // version with a starting hand, gems and timer
  base.writeFloatLE(size, 12)                         // how wide the floor is at the start
  base.writeFloatLE(0, 16)                            // and it never shrinks
  base.writeInt32LE(list.length, base.length - 4)
  const spawns = list.map(([enemy, delay]) => {
    const spawn = Buffer.from(firstSpawn)
    spawn.writeInt32LE(enemy, 0)
    spawn.writeFloatLE(delay, 4)                      // seconds after the one before
    return spawn
  })
  const settings = Buffer.alloc(9)                    // ends with the timer starting at 0
  settings.writeUInt8(hand, 0)
  settings.writeInt32LE(gems, 1)                      // homing, when the hand is level 3 or 4
  return Buffer.concat([base, ...spawns, settings])
}

fs.mkdirSync(out, { recursive: true })
fs.writeFileSync(path.join(out, 'shotgun'), arena({ hand: 3 }))
fs.writeFileSync(path.join(out, 'gigapedes'), arena({ hand: 4, gems: 1000, size: widest - shrinks * 480, spawns: [3, ...Array(99).fill(15)].map(delay => [gigapede, delay]) }))
fs.writeFileSync(path.join(out, 'sensitivity'), arena({ hand: 3, spawns: [...Array(6).fill([squid2, 3]), ...Array(1800).fill([nothing, 1]), [nothing, 36000]] }))
fs.writeFileSync(path.join(out, 'homing'), arena({ hand: 4, gems: 100000 }))
console.log('wrote shotgun, homing, gigapedes and sensitivity to ' + out)
