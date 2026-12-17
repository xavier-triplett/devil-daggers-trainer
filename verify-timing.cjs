// Optional verification for practice.html, with Node 18+.
// node verify-timing.cjs                 tests boundaries offline
// node verify-timing.cjs <directory>     also checks the 18 saved <id>.ddreplay files
// node verify-timing.cjs --download      reads those public runs directly (~26 MB)
// Format: https://github.com/NoahStolk/ddinfo-core/tree/c0e8b84abc13bda40bfe782146423c2ba4148cd8/docs/game-formats
const fs = require('node:fs')
const path = require('node:path')
const assert = require('node:assert/strict')
const { inflateSync } = require('node:zlib')
const source = fs.readFileSync(path.join(__dirname,'practice.html'),'utf8').split('<script>')[1].split('// Interface')[0]
const {sample,postShot,tickMs,edge,holdWindow,readyAt,maxGapMs,idle,band,barPosition,barMs} =
  new Function(source+';return {sample,postShot,tickMs,edge,holdWindow,readyAt,maxGapMs,idle,band,barPosition,barMs}')()

const previous = {timer:postShot,time:0}
for(let gap=1;gap<=70;gap++) {
  for(let hold=0;hold<=60;hold++) {
    const min = Math.max(0,19-Math.floor(gap/2))
    const max = gap>=39 ? 9 : min+8
    const expected = hold<min ? 'Too early' : hold>max ? 'Rapid fire' : 'Shotgun'
    assert.equal(sample(previous,gap*tickMs,(gap+hold)*tickMs).kind,expected)
  }
}
// The page knows the release window at press time. It must agree with the
// verdict at release, including the advice cutoffs, at any tick phase.
for(const prior of [null,previous,{timer:sample(previous,326.3,424).timer,time:424}]) {
  for(let tenth=1;tenth<=900;tenth+=3) {
    const down=(prior?.time??0)+tenth/10
    const {start,w}=holdWindow(prior,down)
    const result=sample(prior,down,down+300)
    if(result)assert.deepEqual(w,result.w)
    const earliest=(start+w.lo)*tickMs, rapid=(start+w.hi+1)*tickMs
    if(w.lo>0) {
      assert.equal(sample(prior,down,earliest-0.01).kind,'Too early')
      assert.equal(sample(prior,down,earliest).kind,'Shotgun')
    }
    if(w.hi>=w.lo&&rapid-0.01>down) assert.notEqual(sample(prior,down,rapid-0.01).kind,'Rapid fire')
    assert.equal(sample(prior,down,Math.max(down,rapid)).kind,'Rapid fire')
  }
}
// The bar: a release lands inside the green zone exactly when the game fires a
// shotgun, for openers, follow-ups and retries, at any tick phase.
let barChecks=0
for(const prior of [null,previous,{timer:sample(previous,326.3,424).timer,time:424},{timer:0,time:500}]) {
  for(let tenth=1;tenth<=1200;tenth+=7) {
    const down=(prior?.time??0)+tenth/10
    const {start,w}=holdWindow(prior,down)
    const [a,b]=band(w)
    for(let held=0;held<barMs;held+=2.9) {
      const up=down+held, result=sample(prior,down,up)
      if(!result) continue
      const raw=(up-start*tickMs)/barMs
      if(Math.abs(raw-a)<1e-9||Math.abs(raw-b)<1e-9) continue
      assert.equal(raw>=a&&raw<b,result.kind==='Shotgun',JSON.stringify({prior,down,up}))
      assert.equal(barPosition(start,up),Math.max(0,Math.min(1,raw)))
      barChecks++
    }
  }
}
// Green sits in two places: the opening click and normal follow-ups.
const close=(x,y)=>x.forEach((v,i)=>assert(Math.abs(v-y[i])<1e-9,x+' vs '+y))
close(band(holdWindow(null,0).w),[0,10*tickMs/barMs])
close(band(holdWindow(previous,50).w),[0.5,0.75])
// The cooldown is fully recovered exactly when a press gets the opening window.
for(const prior of [previous,{timer:0,time:500},{timer:sample(previous,326.3,424).timer,time:424}]) {
  const ready=readyAt(prior)
  assert.equal(holdWindow(prior,ready).w.start,idle)
  assert.notEqual(holdWindow(prior,ready-tickMs).w.start,idle)
}
// Matches the replay-checked rule above: a 39-tick gap restores the full opening window.
assert.equal(readyAt(previous),39*tickMs)
// After rapid fire, one idle tick restores the opening window.
assert.equal(readyAt({timer:0,time:510}),32*tickMs)
assert.equal(maxGapMs,150)
// Near misses: each tick of letting go early leaves about two more ticks of
// cooldown. After 1-2 ticks early it is done within a normal button-up gap,
// so the next shot can only be a quick click, which starts a new chain.
for(let gap=1;gap<=9;gap++)for(const short of [1,2]){
  const w=sample(previous,gap*tickMs,(gap+1)*tickMs).w
  const up=(gap+w.lo-short)*tickMs+1, r=sample(previous,gap*tickMs,up)
  assert.equal(r.kind,'Too early')
  assert(readyAt({timer:r.timer,time:up})-up<=maxGapMs)
}
// A short tap right after a shot leaves the cooldown running much longer.
const tap=sample(previous,50,130)
assert.equal(tap.kind,'Too early')
assert(readyAt({timer:tap.timer,time:130})-130>maxGapMs)
assert.equal(sample(null,0,9*tickMs).kind,'Shotgun')
assert.equal(sample(null,0,10*tickMs).kind,'Rapid fire')
assert.equal(sample(previous,300,375).kind,'Too early')
assert.equal(sample(previous,50,375).kind,'Shotgun')
assert(!edge(previous,50,375,'Shotgun'))
assert(edge(previous,50,349,'Too early'))
// A short follow-up still advances recovery. The next press gets its own window.
const early=sample(previous,326.3,424)
assert.equal(early.kind,'Too early')
assert.equal(early.w.lo,10)
const retry={timer:early.timer,time:424}
const late=sample(retry,474,660)
assert.deepEqual([late.w.lo,late.w.hi,late.kind],[2,10,'Rapid fire'])
const rapid={timer:late.timer,time:660}
assert.equal(sample(rapid,665,695).kind,'Rapid fire')
assert.equal(sample(rapid,720,780).kind,'Shotgun')
assert.equal(sample(previous,2,5),null)
console.log('Timing boundaries passed, bar checked at '+barChecks+' releases')

function parse(file) {
  assert.equal(file.toString('ascii',0,6),'ddrpl.')
  let offset = 80+file.readUInt32LE(50)
  offset += 4+file.readUInt32LE(offset)
  const data = inflateSync(file.subarray(offset+4),{maxOutputLength:128*1024*1024})
  const ticks = []
  const sizes = {1:30,3:32,4:32,5:32,6:45,7:64,12:64,15:64,8:16,9:16,10:28,11:4,13:20}
  const other = {1:10,2:22,4:10,5:12,6:0,7:28}
  let shot=false, rapid=false
  for(let i=0;i<data.length;) {
    const event = data[i++]
    if(event===11) return ticks
    if(event===0) {
      const entity=data[i++]
      assert(sizes[entity])
      // Homing splash can spawn during a normal press. Exclude all homing types.
      if(entity===1 && [1,2,3,5].includes(data[i+29])) {
        if(data[i+28]) shot=true
        else rapid=true
      }
      i+=sizes[entity]
    } else if(event===9) {
      ticks.push({key:data[i+5],alt:data[i+6],shot,rapid})
      i+=ticks.length===1 ? 16 : 12
      assert.equal(data[i-1],10)
      shot=rapid=false
    } else {
      assert(event in other)
      i+=other[event]
    }
  }
  return ticks
}

const ids=[1328,1785,3039,3068,3069,3168,3182,3183,3190,3367,3452,3476,4289,5267,5285,5720,6169,6170]
async function verify(location) {
  const totals={'Shotgun':0,'Too early':0,'Rapid fire':0,openers:0}
  for(const id of ids) {
    let file
    if(location==='--download') {
      const res=await fetch('https://devildaggers.info/api/custom-entries/'+id+'/replay')
      assert(res.ok,'Replay '+id+' unavailable, HTTP '+res.status)
      file=Buffer.from(await res.arrayBuffer())
    } else file=fs.readFileSync(path.join(location,id+'.ddreplay'))
    const ticks=parse(file)
    let prior=null, idle=0
    for(let i=0;i<ticks.length;i++) {
      if(ticks[i].alt) {prior=null;idle=0;continue}
      if(!ticks[i].key) {idle++;continue}
      let end=i
      while(ticks[end]?.key===1&&!ticks[end].alt) end++
      const last=ticks[end]
      if(last?.key!==2||last.alt) {prior=null;idle=0;i=end;continue}
      const context='Replay '+id+' at tick '+end
      // Anchor each trial to an observed normal shot, not a predicted result.
      if(prior) {
        const actual=last.shot?'Shotgun':ticks.slice(i,end+1).some(t=>t.rapid)?'Rapid fire':'Too early'
        assert.equal(sample(prior,i*tickMs,end*tickMs).kind,actual,context)
        totals[actual]++
      }
      if(idle>40) {
        assert.equal(sample(null,i*tickMs,end*tickMs).kind==='Shotgun',last.shot,context)
        totals.openers++
      }
      prior=last.shot?{timer:postShot,time:end*tickMs}:null
      idle=0
      i=end
    }
  }
  console.log(totals)
  assert.deepEqual(totals,{'Shotgun':8198,'Too early':286,'Rapid fire':1369,openers:925})
}
if(process.argv[2]) verify(process.argv[2]).catch(error=>{console.error(error);process.exitCode=1})
