// node make-icon.cjs (Node 22+). The tray and title bar read the same ICO as the desktop shortcut.
const fs = require('node:fs')
const path = require('node:path')
const {crc32, deflateSync} = require('node:zlib')

// Left halves, from top to bottom. Favor a clear silhouette at tray sizes.
const small = [
  '.......f','...wwwwr','..wswsfr','.wsaswrr','.ssasssr','..swwsss',
  '.sdddwss','.adrrdda','.adffddd','..ssdaa.','..wsaadd','...ssadd',
  '....saws','....a.sa','......sa','.......a'
]
const large = [
  '...........f','..........fr','......wwwwfr','....wwsswfrh','...wsswwsfrh',
  '..wssasssrrh','..wssasssarr','.wssaaasssar','.wsaaawssssa','.asssswwsssa',
  '..asdddwwssa','.sadddddawss','.saddrrddaas','.aaddffrddad','..sadddddaaa',
  '...wsaaaasad','..awsasaasdd','...assaassdd','.....asassaa','......aaaaas',
  '......s.ws.s','......a.sa.a','........a.sa','..........a.'
]
const palette={'.':0, d:0x170e0eff, a:0x71625bff, s:0xc4b6a0ff, w:0xfff4d7ff,
  r:0xe12912ff, f:0xff9668ff, h:0x870a04ff, g:0xffcf65ff, b:0x9b551bff}

// Shared sprites in the order used by the launcher and the coach. Each is 16 × 16.
const sprites = [
  small,
  // Dagger, spread, homing, Gigapede, spider, hourglass
  ['......aa','......ss','.......a','.......s','..w....a','..as...s','...aswrr','....aarr',
   '.....bgg','......as','......as','......as','......as','.......s','.......s','.......a'],
  ['.......w','...s...w','...ws..s','....s..s','w...as.a','as...a..','.sa....r','..aa..fr',
   '.....frr','....aarr','.....ahr','......ah','......ah','.......h','.......a','........'],
  ['.......r','......fr','.....wfr','......rh','...s...h','..wws..h','.ass...h','..a....r',
   '..a....s','..sa...s','...s...s','...as..a','....as.a','.....aaa','.......a','........'],
  ['........','.....sss','....aawa','...ss..a','..awa...','..aa....','.sw.....','.asa....',
   '..aas...','...aswww','....assa','.....aaa','......rr','.....rrh','.....ha.','........'],
  ['........','..s.....','..as..rr','...s.frr','s..asrrh','as..ashh','.ss..aaa','..aassa.',
   '...aasss','..sa.arh','.sa..ass','.a..aa..','a..as...','...s....','..a.....','........'],
  ['..wwwwww','...aaaaa','...as...','....s.rr','....as.h','.....as.','......as','.......r',
   '.......r','......sa','.....sa.','....sa.r','....s.fr','...asrrr','...aaaaa','..ssssss'],
  // Eye, gem, broken gem, reticle, clock
  ['........','........','........','......ss','....ss..','..sw..gg','.ws..gwb','sa...gb.',
   'sa...bb.','.sa..abb','..aa..aa','....aa..','......aa','........','........','........'],
  ['.......f','......ff','.....ffr','....ffrr','...ffrrr','..ffrrrr','.ffrrrrr','frrrrrrr',
   '.rhhhhhh','..rhhhhh','...rhhhh','....rhhh','.....rhh','......rh','.......r','........'],
  ['.......s','......sa','.....sa.','....sa..','...ss..s','..ss...s','.ssaa...','aa......',
   '...a..aa','.aa...aa','...a...a','....a...','......a.','..a.....','.......a','........'],
  ['.......w','.....aaw','....s..s','...s...a','..s.....','.a......','.a.....r','wssa..fr',
   'ssa...rr','.a.....h','.a......','..a.....','...a...a','....a..s','.....aaa','.......s'],
  ['.....sss','.......s','.....aaa','...ss...','..s....w','.a.....s','.s.....s','a......s',
   'a......s','a......r','.a......','.a......','..a.....','...aa...','.....aaa','........']
]

function uint(n){
  const b=Buffer.alloc(4)
  b.writeUInt32BE(n)
  return b
}
function chunk(type, bytes){
  const data=Buffer.concat([Buffer.from(type),bytes])
  return Buffer.concat([uint(bytes.length),data,uint(crc32(data))])
}
function png(size, strip=false){
  const width=strip?sprites.length*size:size
  const stride=1+4*width, pixels=Buffer.alloc(stride*size)
  for(let y=0;y<size;y++){
    for(let x=0;x<width;x++){
      const rows=strip?sprites[Math.floor(x/size)]:size<=20?small:large
      const row=rows[Math.floor((y+.5)*rows.length/size)]
      if(row.length*2!==rows.length)throw Error(row)
      const local=x%size
      const col=Math.floor((Math.min(local,size-1-local)+.5)*rows.length/size)
      const pixel=row[col]
      if(!(pixel in palette))throw Error(pixel)
      pixels.writeUInt32BE(palette[pixel],y*stride+1+x*4)
    }
  }
  const header=Buffer.concat([uint(width),uint(size),Buffer.from([8,6,0,0,0])])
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
fs.writeFileSync(path.join(__dirname,'overlay/art/sprites.png'),png(16,true))
const link='<link rel="icon" type="image/png" href="data:image/png;base64,'+png(32).toString('base64')+'">'
for(const page of ['overlay/coach.html','practice.html']){
  const file=path.join(__dirname,page)
  const html=fs.readFileSync(file,'utf8').replace(/<link rel="icon"[^>]*>\r?\n/,'')
  fs.writeFileSync(file,html.replace(/<\/title>(\r?\n)/,'</title>$1'+link+'$1'))
}
