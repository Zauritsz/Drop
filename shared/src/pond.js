// The pond: a low-bit picture drawn pixel by pixel. The water is a row of springs, so it answers to whatever touches it.
const B=[0,8,2,10,12,4,14,6,3,11,1,9,15,7,13,5].map(v=>v/16-.47),hx=s=>s.split(' ').map(h=>[0,2,4].map(i=>parseInt(h.substr(i,2),16)));
const TIMES={ // sky top to horizon, water surface to deep, far and near hills, reeds
 night:['0b1430 101f40 17304f 21485f 356a76','a6e6d8 3f9c9f 277c88 1b6074 154a60 10374d 0b283b','1b3c50 122b3f','081a28'],
 dusk:['1c2048 342f66 63447c a75d7e ea9478','ffe2ba 6cbcae 3c989b 277689 1c5873 16415c 102d47','4a3a68 2c2c55','151a38'],
 morning:['244a74 34628a 6f9fb0 b4cdba ffe0a8','fff6d8 93d5bd 58b9ae 2b8296 26758c 1c5874 153f5a','5f8f9c 3b6f84','1a4358'],
 day:['174c7d 215f92 5a9fc3 96cad2 d8eed6','f4fff0 86d6c4 4cbab4 237f98 207792 185a7a 12415f','5ea08f 38807e','17505a']};
for(const k in TIMES)TIMES[k]=TIMES[k].map(hx);
const timeOf=h=>h<6||h>=21?'night':h<10?'morning':h<17?'day':'dusk';
const WARM=hx('fff0c4 ffcf92 ffa676 f77f66 dc5a64'),FOAM=[255,255,240],WOOD=hx('8a5a44 5d3a38'),DARK=[24,28,48],OFF=hx('2f6f7c 3f8790');
const HW=(()=>{const o=Array(311).fill(0);for(let i=0;i<=600;i++){const t=i/600,u=1-t;o[Math.round(u*u*u*6+3*u*u*t*62+3*u*t*t*118+t*t*t*196)]=3*u*u*t*22+3*u*t*t*102+t*t*t*102}for(let y=196;y<=298;y++)o[y]=Math.sqrt(Math.max(0,10404-(y-196)**2));for(let y=7;y<196;y++)if(!o[y])o[y]=o[y-1];return o})();
const ART={phone:[15,24],pc:[29,19]};
const W2=p=>p.W/2;
class Pond{
 constructor(c,o={}){this.c=c;this.g=c.getContext('2d');this.t=o.t||0;this.seaAt=o.sea||.52;this.dropPx=o.drop||230;this.time=o.time||timeOf(new Date().getHours());this.floats=[];this.dots=[];this.level=this.shown=.95;this.mode='float';this.vy=this.sq=this.sv=0;this.want=null;this.big=this.bigTo=1}
 size(w,h){const P=this.P=Math.max(3,Math.round(h/260));this.W=Math.max(40,Math.ceil(w/P));this.H=Math.max(60,Math.ceil(h/P));this.c.width=this.W;this.c.height=this.H;this.im=this.g.createImageData(this.W,this.H);this.sea=Math.round(this.H*this.seaAt);this.k=this.dropPx/P/298;this.h=new Float32Array(this.W);this.v=new Float32Array(this.W);this.y=this.sea+6;this.cw=Math.ceil(this.W/2);this.ch=Math.ceil((this.H-this.sea)/2)+2;this.dye=new Float32Array(this.cw*this.ch);this.old=new Float32Array(this.cw*this.ch);this.half=0;this.ring=null}
 push(x,f,r){for(let i=Math.max(0,x-r*3|0);i<Math.min(this.W,x+r*3);i++)this.v[i]+=f*Math.exp(-(((i-x)/r)**2))}
 surf(x){x=Math.max(0,Math.min(this.W-1,Math.round(x)));return this.sea+this.h[x]+1.5*Math.sin(x*.045+this.t*.7)+.9*Math.sin(x*.095-this.t*.95)}
 // The drop melts into the water and colours it. Then a new one falls in from the sky ('in'), or the water gathers into one again ('up').
 out(){if(this.mode=='float'){this.mode='melt';this.vy=0;this.ring={y:4,r:12,s:.085};this.push(W2(this),.9,16)}}
 next(how,delay,show){this.out();this.want={how,delay,show}}
 // How far from the middle the drop reaches where it meets the water.
 foot(s){const v=298-(this.y-s)/this.k;return v>6&&v<298?HW[Math.round(v)]*this.k:0}
 // Colour in the water: carried by the current, by two whirls under the melting drop, and slowly thinning out.
 stir(){const{cw,ch,t}=this,cx=this.W/4,R=this.ring,a=this.dye,o=this.old,up=this.mode=='rise',keep=up?.955:this.mode=='away'?.972:.984;const flow=this.mode=='melt'||this.mode=='away';this.dye=o;this.old=a;let sum=0;
  if(R){R.y+=.1+R.s*1.5;R.r+=.17;R.s*=.985;if(R.s<.004)this.ring=null}
  for(let y=0,p=0;y<ch;y++)for(let x=0;x<cw;x++,p++){let u=.3*Math.sin(y*.27+t*1.1)+.2*Math.sin(x*.21-t*.8+y*.11),w=.2*Math.sin(x*.33+t*.9)+.12*Math.sin(x*.71-t*1.3);if(flow)u+=Math.max(-1.1,Math.min(1.1,(x-cx)*.075))*Math.exp(-y/7);
   if(R)for(let q=-1;q<2;q+=2){const dx=x-cx-q*R.r,dy=y-R.y,g=q*R.s*Math.exp(-(dx*dx+dy*dy)/(R.r*R.r*1.1));u+=g*dy;w-=g*dx}
   if(up){const dx=x-cx,l=Math.hypot(dx,y)+4;u-=dx/l*.9;w-=y/l*.9}
   const X=Math.max(0,Math.min(cw-1.01,x-u)),Y=Math.max(0,Math.min(ch-1.01,y-w)),i=X|0,j=Y|0,m=X-i,n=Y-j,z=j*cw+i;sum+=o[p]=((a[z]*(1-m)+a[z+1]*m)*(1-n)+(a[z+cw]*(1-m)+a[z+cw+1]*m)*n)*keep}
  this.wetness=sum;const f=this.mode=='away'?0:this.foot(this.surf(this.W/2))/2;if(f>0){const full=this.mode=='melt'?1:up?.75:.5,deep=this.mode=='melt'?4:2;for(let y=0;y<deep;y++)for(let x=Math.max(0,Math.ceil(cx-f));x<=Math.min(cw-1,cx+f);x++){const p=y*cw+x;o[p]=Math.max(o[p],full*(1-y*.12))}}}
 step(d){this.t+=d;const{h,v,W}=this;for(let n=0;n<2;n++){for(let i=0;i<W;i++){v[i]+=(h[i?i-1:0]+h[i<W-1?i+1:W-1]-2*h[i])*.16-h[i]*.004;v[i]*=.988}for(let i=0;i<W;i++)h[i]=Math.max(-13,Math.min(13,h[i]+v[i]*.5))}
  const s=this.surf(W/2),bh=292*this.k;let lean=0;
  if(this.mode=='fall'){this.vy+=330*d;this.y+=this.vy*d;lean=Math.min(.14,this.vy*.0009);if(this.y>s+3){this.push(W/2,2.2,15);this.ring={y:3,r:7,s:.1};for(let i=0;i<20;i++){const q=i%2?1:-1;this.dots.push({x:W/2+q*(8+Math.random()*12),y:this.sea-2,a:q*(8+Math.random()*34),b:-(30+Math.random()*58),z:Math.random()<.35?2:1})}this.vy*=.3;this.mode='float';this.sv-=5}}
  else if(this.mode=='melt'){this.vy+=(66-this.vy)*1.5*d;this.y+=this.vy*d;lean=-.2;if(Math.random()<.12)this.push(W/2+(Math.random()-.5)*30,.7,5);if(this.y>s+bh*(1+this.sq)+2){this.mode='away';this.push(W/2,-1.3,9)}}
  else if(this.mode=='away'){const w=this.want;if(w&&(w.delay-=d)<=0){this.want=null;w.show();this.shown=this.level;if(w.how=='in'){this.mode='fall';this.y=-10;this.vy=40}else{this.mode='rise';this.y=s+bh+3;this.vy=0;this.ring=null}}}
  else if(this.mode=='rise'){this.vy+=(-58-this.vy)*2.2*d;this.y+=this.vy*d;lean=.1;if(this.y<s+12){this.mode='float';this.push(W/2,-1.2,12)}}
  else{this.vy+=(Math.max(-26,Math.min(26,s+6-this.y))*15-this.vy*3)*d;this.y+=this.vy*d}
  if((this.half^=1))this.stir();
  if(Math.random()<.02)this.push(Math.random()*W,.35,3);
  this.sv+=((lean-this.sq)*130-this.sv*(this.mode=='melt'?16:7))*d;this.sq+=this.sv*d;this.shown+=(this.level-this.shown)*Math.min(1,6*d);this.big+=(this.bigTo-this.big)*Math.min(1,9*d);
  for(const f of this.floats)f.glow=(f.glow||0)+((f.lit?1:0)-(f.glow||0))*Math.min(1,4*d);
  this.dots=this.dots.filter(q=>{q.b+=190*d;q.x+=q.a*d;q.y+=q.b*d;if(q.b>0&&q.y>this.surf(q.x)){this.push(q.x,.5*q.z,1.5);return 0}return 1})}
 draw(){const{W,H,t,im,sea}=this,[SKY,SEA,HILL,[REED]]=TIMES[this.time],D=im.data,k=this.k*this.big,cx=W/2+1.3*Math.sin(t*.6),sy=1+this.sq,sx=1-this.sq*.8,bh=292*k*sy,top=this.y-bh,vis=this.mode!='away',lean=.05*Math.sin(t*.6+1),glow=vis?Math.max(0,1-Math.abs(this.y-sea-9)/90):0;
  const touch=Math.max(0,Math.min(1,(this.y-this.surf(W/2)+1)/5)),{dye,cw,ch}=this,wet=this.wetness>.5;const dark=this.time=='night'||this.time=='dusk',ox=Math.round(W*.79),oy=Math.round(this.time=='dusk'?sea-26:this.time=='morning'?sea-34:H*.17),or=this.time=='dusk'?13:9,ORB=this.time=='night'?[238,244,220]:this.time=='dusk'?[255,208,140]:[255,246,205],sf=[],h1=[],h2=[];
  for(let x=0;x<W;x++){sf[x]=Math.round(this.surf(x));h1[x]=sea-17-7*Math.sin(x*.035+1)-3.5*Math.sin(x*.083+2);h2[x]=sea-7-5*Math.sin(x*.035+3.4)-2.5*Math.sin(x*.083+6.8)}
  for(let y=0,p=0;y<H;y++)for(let x=0;x<W;x++,p+=4){const b=B[(y&3)*4+(x&3)],e=y-sf[x];let c;
   if(e<0){let q=y/sea*4.5+b*.9;const r=Math.hypot(x-ox,y-oy);if(r>or)q+=Math.max(0,1.1-(r-or)/16);
    if(y<sea*.8){const n=Math.sin(x*.052+t*.05+Math.sin(y*.11)*1.3)+Math.sin(x*.021-t*.03+y*.19)+Math.sin(y*.33+1);if(n>1.55)q+=.8*(n-1.2)}
    c=SKY[Math.max(0,Math.min(4,Math.floor(q)))];
    if(this.time=='night'&&y<sea*.8){const n=(x*7919+y*104729)%2311;if(n<7&&Math.sin(t*1.3+n*9)>-.3)c=n<2?FOAM:SEA[0]}
    if(r<or){c=ORB;if(this.time=='night'&&Math.hypot(x-ox+4,y-oy-3)<or-1.6)c=SKY[1]}
    if(y>h1[x])c=HILL[0];if(y>h2[x])c=HILL[1]}
   else{const dp=e/(H-sea);let q=.9+dp*6.2+.55*Math.sin(x*.07+y*.21+t*.55)*Math.sin(x*.031-y*.13-t*.4);if(Math.sin(y*1.9+Math.sin(x*.05+t*.5)*1.4)*Math.sin(x*.09+y*.7+t*.45)>.86&&e>3)q-=1.5;
    c=e==0?FOAM:e==1?SEA[0]:SEA[Math.max(1,Math.min(6,Math.floor(q+b*.75)))];
    if(e>1&&e<44&&Math.abs(x-ox+2*Math.sin(y*.7+t*1.4))<or*.8-e*.1&&Math.sin(y*1.5-t)>.25)c=ORB;
    if(glow>0&&e>1&&e<58){const m=Math.abs(x-cx+3.5*Math.sin(y*.55+t*1.7));if(m<(24-e*.3)*glow&&(Math.sin(y*1.25+t*1.1)>.1||e<4)&&b<.42-e*.012)c=e<26?WARM[2]:WARM[3]}
    if(wet&&e>1){const X=Math.min(cw-1.01,x/2),Y=Math.min(ch-1.01,e/2),i=X|0,j=Y|0,m=X-i,n=Y-j,z=j*cw+i,g=(dye[z]*(1-m)+dye[z+1]*m)*(1-n)+(dye[z+cw]*(1-m)+dye[z+cw+1]*m)*n;if(g>.05){const z=g+b*.42;if(z>.4)c=WARM[Math.max(1,Math.min(4,Math.floor(4.5-g*3+b*.8)))];else if(z>.17)c=[0,1,2].map(i=>c[i]*.55+WARM[3][i]*.45)}}}
   if(vis&&e<2&&y>=top&&y<=this.y){const v=(y-top)/bh*292+6,u=(x-cx-(this.y-y)*lean)/(k*sx);let w0=HW[Math.max(0,Math.min(298,Math.round(v)))]+4*Math.min(1,v/160)*Math.sin(v*.035-t*2.2);const a=Math.abs(u),foot=touch?Math.min(w0+3/k,touch*8/k*Math.exp(Math.min(0,e)/3.2)):0;w0+=foot;
    if(a<w0){const lv=300-296*this.shown+7*Math.sin(u*.03+t*2.1)+3*Math.sin(u*.055-t*1.5);let w;
     if(this.shown<.995&&v<lv)w=OFF[a>w0-1.3/k?1:0];else if(this.shown<.995&&v<lv+2/k)w=WARM[0];else{let q=.9+v/310*2.6-u/240*1.3-Math.max(0,1-Math.hypot(u-38,v-245)/120)*2.4+b*.8;if(a>w0-1.2/k)q+=u<0?1.3:-1;w=WARM[Math.max(0,Math.min(4,Math.floor(q)))]}
     if(v>95&&v<152&&Math.abs(u+34+(v-95)*.55)<6.5)w=FOAM;
     c=w}}
   D[p]=c[0];D[p+1]=c[1];D[p+2]=c[2];D[p+3]=255}
  const set=(x,y,c)=>{x|=0;y|=0;if(x>=0&&x<W&&y>=0&&y<H){const p=(y*W+x)*4;D[p]=c[0];D[p+1]=c[1];D[p+2]=c[2]}};
  // devices: little lanterns on rafts
  for(const f of this.floats){const[w,z]=ART[f.kind],bob=(this.surf(f.x)-sea)*.8,x0=Math.round(f.x-w/2+Math.sin(t*.5+f.x)),y0=Math.round(f.y+bob)-z;f.bob=bob;f.at=[f.x,y0];
   for(let i=0;i<z;i++)for(let j=0;j<w;j++){const ex=!i||i==z-1,ey=!j||j==w-1;if(ex&&ey)continue;if(ex||ey){set(x0+j,y0+i,DARK);continue}const q=B[(i&3)*4+(j&3)],m=Math.hypot((j-w/2+.5)*.8,i-z*.55)/9;
    set(x0+j,y0+i,f.kind=='phone'&&i==z-3&&Math.abs(j-7)<3?DARK:f.glow>.5+q*.9?WARM[Math.max(0,Math.min(3,Math.floor(m*1.8+q+.35-.15*Math.sin(t*2+f.x))))]:OFF[i+j>5&&i+j<9?1:0])}
   for(let j=-3;j<w+3;j++){set(x0+j,y0+z,WOOD[0]);if(j>-3&&j<w+2)set(x0+j,y0+z+1,WOOD[1]);if((j+Math.floor(t*2))%5)set(x0+j,y0+z+2,SEA[1])}
   if(f.glow>.1)for(let i=0;i<6;i++)for(let j=0;j<w;j++)if(i%2&&B[(i&3)*4+(j&3)]<.45*f.glow-i*.07)set(x0+j+1.5*Math.sin(i*.8+t*1.5),y0+z+3+i,WARM[2])}
  for(const[x0,l]of[[4,34],[8,46],[12,29],[17,20],[W-5,40],[W-10,27],[W-14,36]])for(let i=-10;i<l;i++){const x=x0+Math.sin(t*.55+x0)*(i>0?i*i:0)*.0028;set(x,sea+4-i,REED);if(i>l-9&&i<l-2&&l>28){set(x+1,sea+4-i,REED);set(x-1,sea+4-i,REED)}}
  if(dark)for(let i=0;i<9;i++){const x=W*(.5+.47*Math.sin(t*.11+i*2.4)),y=sea-14-22*(.5+.5*Math.sin(t*.17+i*1.7))-4*Math.sin(t*.9+i);if(Math.sin(t*1.1+i*2.1)>.1){set(x,y,WARM[0]);if(Math.sin(t*1.1+i*2.1)>.7){set(x+1,y,WARM[1]);set(x-1,y,WARM[1]);set(x,y+1,WARM[1]);set(x,y-1,WARM[1])}}}
  for(const q of this.dots)for(let a=0;a<q.z;a++)for(let b=0;b<q.z;b++)set(q.x+a,q.y+b,q.z>1?SEA[0]:FOAM);
  this.g.putImageData(im,0,0);const s=this.surf(W/2);
  this.at={x:cx*this.P,y:(this.y-bh*.4)*this.P,sx,sy,o:vis?Math.max(0,Math.min(1,this.mode=='melt'?1-(this.y-s-10)/14:1-(this.y-s-22)/20)):0}}
}
