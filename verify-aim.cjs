const assert = require('node:assert/strict')
const vm = require('node:vm')
const source = require('node:fs').readFileSync(__dirname+'/aim.html','utf8').split('<script>')[1].split('</script>')[0]
const element = {dataset:{baseline:"0.186"},getContext(){},valueAsNumber:2}
let time=0
const context=vm.createContext({document:{querySelector:()=>element,addEventListener(){},exitPointerLock(){}},
  window:{},performance:{now:()=>time}})
const run=code=>vm.runInContext(code,context)
run(source)
assert.equal(element.value,'0.186')
assert.equal(element.readOnly,true)
run('base=.186; order=[1]; round=0; active=true; start=0; x=y=0; document.onmousemove({movementX:100,movementY:-50})')
assert.ok(Math.abs(run('x')-.1116)<1e-8 && Math.abs(run('y')+.0558)<1e-8)
for(const winner of [-1,0,1,2]){
  run('reset(); active=true; begin(0)')
  const ids=Array.from(run('order'))
  assert.deepEqual(ids.slice(0,3),ids.slice(3).reverse())
  for(let i=0;i<6;i++){
    const start=i*11000+1000
    for(let wave=0;wave<5;wave++){
      time=start+wave*2000+(ids[i]===winner?200:900)
      run('advance(performance.now()); x=y=0; canvas.onmousedown({button:0})')
      assert.equal(run('targets.length'),3)
      run('while(targets.length){[x,y]=targets[0]; canvas.onmousedown({button:0})}')
    }
    run('advance('+(start+10000)+')')
  }
  assert.match(element.innerHTML,[/No clear winner/,/Try 1.7/,/Keep your current speed/,/Try 2.3/][winner+1])
  assert.match(element.innerHTML,/30\/30<\/td><td>10<\/td><td>1.35/)
}
