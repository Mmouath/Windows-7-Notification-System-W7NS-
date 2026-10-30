import struct, zlib, pathlib

def png(size, path):
    glyph={'W':['10001','10001','10001','10101','10101','10101','01010'],'7':['11111','00001','00010','00100','01000','01000','01000'],'N':['10001','11001','10101','10011','10001','10001','10001'],'S':['01111','10000','10000','01110','00001','00001','11110']}
    scale=max(1,size//55); text='W7NS'; tw=4*5*scale+3*scale; th=7*scale; x0=(size-tw)//2; y0=(size-th)//2
    rows=[]
    for y in range(size):
      row=bytearray()
      for x in range(size):
        t=y/max(1,size-1); c=(int(38+30*t),int(63+31*t),int(89+39*t),255)
        cx=x-x0; cy=y-y0; ci=cx//(6*scale); gx=(cx%(6*scale))//scale; gy=cy//scale
        if 0<=ci<4 and gx<5 and 0<=gy<7 and glyph[text[ci]][gy][gx]=='1': c=(247,250,253,255)
        row.extend(c)
      rows.append(b'\0'+row)
    def chunk(k,d): return struct.pack('!I',len(d))+k+d+struct.pack('!I',zlib.crc32(k+d)&0xffffffff)
    raw=b''.join(rows); data=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('!2I5B',size,size,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(raw))+chunk(b'IEND',b'')
    pathlib.Path(path).write_bytes(data)
base=pathlib.Path('W7NS/src/W7NS.Package/Assets')
for n,f in [(44,'Square44x44Logo.png'),(150,'Square150x150Logo.png'),(50,'StoreLogo.png')]: png(n,base/f)

