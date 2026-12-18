// node make-icon.cjs (Node 22+). The tray and title bar read the same ICO as the desktop shortcut.
// One half of the skull, from the horn tips down. Use a simpler cut at small sizes.
const fs = require('node:fs')
const path = require('node:path')
const {crc32, deflateSync} = require('node:zlib')

const small = [
  'f.......',
  'of..rrrr',
  'ro.rfooo',
  '.rroofff',
  '.roofhho',
  '..rooooo',
  '..rddooo',
  '..rddddo',
  '...odddo',
  '...roood',
  '....rodd',
  '....rooo',
  '.....ror',
  '.....r.r',
  '.......r',
  '........',
]
const large = [
  'f...........',
  'of..........',
  'rof....rrrrr',
  'rof..rrfoooo',
  '.ro.rofhhfff',
  '.rrrrofoooff',
  '..rroooooffo',
  '...roooooofo',
  '...rodoooooo',
  '...rodddoooo',
  '...rodddddoo',
  '...rrodddddo',
  '....roddddoo',
  '....rfoooood',
  '....rroooood',
  '.....rrooodd',
  '......rooooo',
  '......rororo',
  '......rororo',
  '......rororo',
  '......r.r.ro',
  '........r.rr',
  '..........r.',
  '............',
]
const palette = {'.':0,d:0x210e0aff,r:0x94351aff,o:0xe8602cff,f:0xff9c54ff,h:0xffdd9dff}

function uint(n){
  const b=Buffer.alloc(4)
  b.writeUInt32BE(n)
  return b
}
function chunk(type, bytes){
  const data=Buffer.concat([Buffer.from(type),bytes])
  return Buffer.concat([uint(bytes.length),data,uint(crc32(data))])
}
function png(size){
  const rows=size<=32?small:large
  const stride=1+4*size, pixels=Buffer.alloc(stride*size)
  for(let y=0;y<size;y++){
    const row=rows[Math.floor((y+.5)*rows.length/size)]
    if(row.length*2!==rows.length)throw Error(row)
    for(let x=0;x<size;x++){
      const col=Math.floor((Math.min(x,size-1-x)+.5)*rows.length/size)
      pixels.writeUInt32BE(palette[row[col]],y*stride+1+x*4)
    }
  }
  const header=Buffer.concat([uint(size),uint(size),Buffer.from([8,6,0,0,0])])
  return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),chunk('IDAT',deflateSync(pixels)),chunk('IEND',Buffer.alloc(0))])
}

const sizes=[16,20,24,32,40,48,64,96,128,256]
const directory=Buffer.alloc(6+16*sizes.length)
directory.writeUInt16LE(1,2)
directory.writeUInt16LE(sizes.length,4)
let offset=directory.length
const images=sizes.map((size,i)=>{
  const at=6+16*i, bytes=png(size)
  directory[at]=directory[at+1]=size%256
  directory.writeUInt16LE(1,at+4)
  directory.writeUInt16LE(32,at+6)
  directory.writeUInt32LE(bytes.length,at+8)
  directory.writeUInt32LE(offset,at+12)
  offset+=bytes.length
  return bytes
})
fs.writeFileSync(path.join(__dirname,'overlay/src/dagger.ico'),Buffer.concat([directory,...images]))
const link='<link rel="icon" type="image/png" href="data:image/png;base64,'+png(32).toString('base64')+'">'
for(const page of ['overlay/coach.html','practice.html']){
  const file=path.join(__dirname,page)
  const html=fs.readFileSync(file,'utf8').replace(/<link rel="icon"[^>]*>\r?\n/,'')
  fs.writeFileSync(file,html.replace(/<\/title>(\r?\n)/,'</title>$1'+link+'$1'))
}
