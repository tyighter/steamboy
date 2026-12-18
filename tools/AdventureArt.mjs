// Original pixel tiles for Adventure. Run with node tools/AdventureArt.mjs.
// All positions are logical pixels. No source images, third party libraries or downloads.
import {deflateSync,crc32} from 'node:zlib';
import {writeFileSync} from 'node:fs';

const u32=n=>{const b=Buffer.alloc(4);b.writeUInt32BE(n);return b;};
function chunk(type,data){
    const contents=Buffer.concat([Buffer.from(type),data]);
    return Buffer.concat([u32(data.length),contents,u32(crc32(contents))]);
}
let put,seed;
function roll(n){seed=(Math.imul(seed,1664525)+1013904223)>>>0;return Math.floor(n*seed/4294967296);}
function sheet(file,w,h,cols,rows,paint,scale=1){
    const width=w*cols*scale,height=h*rows*scale,stride=width*4+1;
    const data=Buffer.alloc(stride*height);
    for(let row=0;row<rows;row++)for(let col=0;col<cols;col++){
        seed=(col+87*row+1)*179;
        put=(x,y,c)=>{
            if(x<0||y<0||x>=w||y>=h)return;
            for(let i=0;i<scale;i++)for(let j=0;j<scale;j++)
                data.writeUInt32BE(c===null?0:(parseInt(c,16)*256+255)>>>0,
                    ((row*h+y)*scale+j)*stride+1+((col*w+x)*scale+i)*4);
        };
        paint(col,row);
    }
    const head=Buffer.concat([u32(width),u32(height),Buffer.from([8,6,0,0,0])]);
    writeFileSync(new URL('../assets/Adventure/'+file+'.png',import.meta.url),Buffer.concat([
        Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',head),chunk('IDAT',deflateSync(data)),chunk('IEND',Buffer.alloc(0))]));
}
function box(x,y,w,h,c){for(let j=0;j<h;j++)for(let i=0;i<w;i++)put(x+i,y+j,c);}
function oval(x,y,a,b,c){
    for(let j=-b;j<=b;j++){
        const d=Math.round(a*Math.sqrt(1-j*j/(b*b)));
        box(x-d,y+j,2*d+1,1,c);
    }
}
const ink='342535',burn='5c3340',oak='955045',wood='ca7950',gold='ffbe5f',cream='ffefba',navy='293456';
const roofs=[
    ['5f3041','913849','c64c43','e76d41','ffab59'],
    ['263054','294b70','326d91','4295aa','76ccd0'],
    ['3a304b','604073','935680','bb708b','eea194'],
    ['213846','225350','2d7966','49a074','89c878'],
    ['6d3941','ac5134','d98434','efaa44','ffda7b']
];
const leaves=[
    ['273e48','235846','3b8053','64a946','96cc56','d2e779'],
    ['25394d','22535b','25816c','44a779','80cf86','c7ed94'],
    ['523448','9f4640','ce5f36','e99233','ffbd45','ffdf73'],
    ['24344a','21485b','2a6465','438578','77b383','b3d797'],
    ['47304d','863f66','b45b7e','e78399','ffacaf','ffe4cb']
];
function tuft(x,y,r,p){
    oval(x,y,r,r-1,p[0]);oval(x,y-1,r-1,r-1,p[1]);
    for(let j=0;j<10;j++){
        const a=x+roll(r*2-3)-r+1,b=y+roll(r)-r+2;
        const light=2+roll(2)+(b<y-r/2?1:0);
        oval(a,b,2+roll(2),2,p[light-1]);box(a-2,b-1,4,2,p[light]);box(a-1,b-2,2,1,p[light+1]);
    }
}
function flowers(x,y,p){
    for(let i=0;i<8;i++){
        const a=x+roll(24)-12,b=y-roll(6);
        box(a,b,1,4,'346141');box(a-1,b+2,3,1,'77ac38');
        box(a-1,b,3,1,p);box(a,b-1,1,3,p);put(a,b,gold);
    }
}
function windowPane(x,y){
    box(x-1,y-1,12,15,oak);box(x,y,10,13,ink);
    for(let i=1;i<9;i+=5){
        box(x+i,y+1,3,10,'ba623d');box(x+i,y+2,3,8,gold);
        box(x+i,y+3,2,6,cream);
    }
    box(x,y+5,10,1,burn);box(x-2,y+12,14,2,burn);box(x-2,y+12,13,1,wood);
}
function chimney(x,y){
    box(x,y,9,17,ink);box(x+1,y,7,16,oak);
    for(let j=1;j<15;j+=3){box(x+1,y+j,5,2,wood);put(x+2+roll(4),y+j,oak);}
    box(x-2,y-1,13,5,ink);box(x-1,y,11,2,'ae6660');box(x-1,y,9,1,'fac086');
}
function slope(x,y,half,height,taper,p){
    for(let i=0;i<height;i++){
        let d=half-Math.floor(taper*(height-1-i)/height),l=x-d;
        box(l-2,y+i,2*d+4,1,ink);
        box(l,y+i,d*2,1,p[i%5===4?1:2]);
        for(let k=l+1;k<x+d-1;k++){
            const tile=(k+Math.floor(i/5)*3)%7;
            if(i%5===4||tile===0)continue;
            put(k,y+i,p[(k>x+d-7?1:2)+(i%5===0||tile===1?1:0)+(!roll(14)?1:0)]);
        }
        box(l,y+i,2,1,p[4]);box(x+d-2,y+i,2,1,p[0]);
    }
    box(x-half-2,y+height,half*2+4,4,ink);box(x-half-1,y+height,half*2+2,2,p[1]);
    box(x-half,y+height,half*2,1,p[3]);
    const ridge=half-taper;
    box(x-ridge-3,y-3,2*ridge+6,4,ink);box(x-ridge-2,y-2,ridge*2+4,2,p[3]);
    box(x-ridge-1,y-2,ridge*2+1,1,p[4]);
}
function gable(x,y,n,p){
    for(let i=0;i<=n;i++){
        box(x-i-2,y+i,2*i+5,2,ink);box(x-i,y+i,2*i+1,2,wood);
        if(i>2)box(x-i+2,y+i,i*2-3,1,i%3?p[1]:p[0]);
        box(x-i-1,y+i,2,1,cream);
    }
    box(x-n-2,y+n+1,2*n+5,2,ink);
    oval(x,y+n-4,4,4,burn);oval(x,y+n-4,3,3,gold);oval(x-1,y+n-5,1,1,cream);
    box(x,y+n-7,1,7,burn);box(x-3,y+n-4,7,1,burn);
}
function lodge(kind,tint){
    const p=roofs[tint],wall=['ffdfa0','f7cf96','ffc686','eac59b'][kind];
    const shade=['db955d','d7a066','c77b54','b58777'][kind];
    box(10,33,60,46,ink);box(12,36,56,41,shade);box(13,41,51,34,wall);
    for(let i=0;i<95;i++)box(13+roll(50),42+roll(30),1+roll(3),1,shade);
    if(kind===3)for(let i=0;i<7;i++)for(let j=12;j<63;j+=9)
        box(j+(i%2)*3,42+i*4,7,3,roll(3)?shade:'d6b491');
    for(let y=70;y<=75;y+=5)for(let x=11;x<65;x+=8){
        box(x,y,8,4,burn);box(x,y,7,3,'95757a');box(x,y,6,1,'d4aba0');
    }
    for(let x of [12,30,47,65]){
        box(x-1,37,5,36,burn);box(x,38,2,34,oak);box(x,41,1,29,wood);
        box(x-1,69,5,3,burn);box(x-1,69,4,1,wood);
        box(x-1,43,5,2,burn);
    }
    box(10,36,60,5,burn);box(10,39,60,1,wood);
    for(let x of [17,53]){
        windowPane(x,49);
        if(kind===1||kind===2){
            for(let j=0;j<6;j++){
                let c=j%2?cream:p[3];
                box(x-4+j*3,44,3,6,c);box(x-4+j*3,49,3,2,j%2?'dea264':p[1]);
            }
            box(x-4,43,18,1,burn);
        }
        if(kind!==3){
            box(x-2,64,14,5,burn);box(x-1,65,12,2,wood);
            for(let i=0;i<14;i++){let a=x-1+roll(12);box(a,62+roll(2),2,2,'49834a');put(a,62+roll(2),i%2?'ff7161':cream);}
        }
    }
    box(31,58,18,21,ink);box(33,61,14,16,oak);box(34,62,11,15,burn);
    for(let x=35;x<45;x+=3){box(x,63,2,13,oak);box(x,63,1,12,wood);}
    box(36,64,8,5,burn);box(37,65,6,3,gold);box(39,65,1,3,burn);box(43,71,2,2,gold);
    box(30,77,20,3,ink);box(31,77,18,2,'c18e77');box(31,77,18,1,'f7ce99');
    box(30,37,20,25,ink);box(31,38,18,23,wood);box(32,39,16,21,burn);
    for(let x of [31,47])for(let y of [38,60])put(x,y,gold);
    if(kind===0||kind===2)chimney(kind===0?54:18,6);
    slope(40,kind===1?18:12,34,kind===1?16:22,[10,4,15,8][kind],p);
    if(kind===0)gable(40,14,16,p);
    if(kind===1)for(let x of [23,56])gable(x,10,10,p);
    if(kind===2){
        box(31,7,18,18,ink);box(32,7,16,17,wall);
        oval(40,18,4,4,burn);oval(40,18,3,3,cream);box(40,15,1,4,ink);box(40,18,3,1,ink);
        slope(40,4,11,6,8,p);
    }
    if(kind===3)for(let x of [15,65]){
        box(x-7,19,14,25,ink);box(x-6,19,12,23,shade);
        for(let i=22;i<42;i+=4)box(x-6,i,10,2,wall);
        box(x-2,25,4,10,burn);box(x-1,26,2,6,gold);slope(x,5,10,14,9,p);
    }
}
sheet('village-houses',80,80,4,5,lodge);

// One row per region. Each cell is anchored at bottom centre.
function scenery(kind,region){
    const p=leaves[region],bloom=['ff765d','fff7ca','fff0a4','beafff','ffe2ce'][region];
    if(kind<2){
        box(17,23,7,22,burn);box(18,28,4,16,oak);box(18,32,1,12,wood);
        for(let i=0;i<6;i++){box(17-i,40+i,6,1,burn);box(20+i,40+i,6,1,burn);}
        if(region===3||kind===1&&region===1){
            for(let i=0;i<3;i++){
                let base=39-i*10,radius=17-i*3;
                for(let j=0;j<16;j++){
                    const d=radius-Math.floor(j*radius/16);
                    for(let k=-d;k<=d;k++){
                        const fringe=(k+24)%5===1?1:0;
                        put(20+k,base-j+fringe,p[Math.max(0,Math.min(5,Math.floor(j/3)+roll(2)-(k>d/2?2:0)))]);
                    }
                }
            }
        }else{
            oval(20,23,16,15,p[0]);oval(20,20,15,14,p[1]);
            for(let [x,y,r] of [[19,31,8],[10,29,7],[29,28,8],[9,21,7],[19,23,8],[30,20,7],[14,14,8],[25,13,7],[20,10,7]]){
                tuft(x,y,r,p);
                if(kind===1&&region!==3){oval(x-1,y,2,2,burn);oval(x-1,y-1,2,2,'ed5740');put(x-2,y-2,cream);}
            }
        }
    }
    if(kind===2){
        for(let x=4;x<40;x+=8){
            box(x-1,37,3,9,'325850');box(x,37,2,7,'668d38');
            if(region===2){
                for(let j=0;j<7;j++){
                    let a=x-4+j,y=32+roll(6);
                    box(a,y,1,45-y,'cc8936');box(a,y,1,4,'ffe67e');put(a+1,y+1,'ffce49');
                }
            }else tuft(x,40,5,region===4?leaves[0]:p);
        }
        if(region!==2)flowers(20,41,bloom);
    }
    if(kind===3){
        for(let y of [35,41]){box(0,y,40,4,burn);box(0,y,40,2,wood);box(0,y,40,1,'ffcc8b');}
        for(let x of [6,26]){
            box(x,32,6,15,ink);box(x+1,33,4,13,oak);box(x+1,33,2,12,wood);
            box(x,32,6,3,wood);box(x,32,6,1,cream);put(x+2,37,burn);
        }
    }
    if(kind===4){
        box(18,18,4,29,ink);box(19,17,1,29,wood);box(16,42,8,5,ink);box(16,43,7,1,wood);
        box(14,12,12,14,ink);box(15,14,10,10,wood);box(16,14,8,8,gold);
        box(17,15,6,6,cream);box(19,15,2,5,'ffffff');box(14,22,12,2,burn);
        for(let i=0;i<6;i++)box(19-i,7+i,2*i+2,1,navy);
        box(12,12,16,2,ink);box(18,6,4,2,gold);box(16,26,8,1,gold);
        for(let y=28;y<39;y++){const n=Math.min(6,39-y);box(22,y,n,1,roofs[region][2]);put(21+n,y,gold);}
    }
    if(kind===5){
        for(let i=0;i<9;i++){
            let x=5+roll(30),y=35+roll(10);box(x,y,1,4,p[1]);box(x-1,y,3,2,bloom);put(x,y,gold);
        }
    }
    if(kind===6){
        box(13,35,14,11,burn);box(14,36,11,9,wood);box(15,37,2,6,gold);
        box(11,33,18,5,burn);box(12,34,15,2,'ee9454');tuft(20,28,8,leaves[0]);
        for(let i=0;i<12;i++){let a=13+roll(14),b=24+roll(8);box(a,b,2,2,bloom);put(a,b,gold);}
    }
    if(kind===7){
        for(let x of [6,31])box(x,17,4,29,burn);
        box(4,32,32,14,ink);box(5,33,30,11,oak);
        for(let i=0;i<5;i++)box(6+6*i,33,4,10,wood);
        for(let i=0;i<2;i++)for(let j=0;j<8;j++){
            let x=9+3*j,y=31-3*i;oval(x,y,2,2,['e55544','93bf48','ffac3d'][Math.floor(j/3)]);put(x-1,y-1,cream);
        }
        for(let i=0;i<7;i++){
            let x=2+5*i;box(x,11,5,11,i%2?cream:roofs[region][3]);box(x,20,5,4,i%2?'eca45d':roofs[region][1]);
            box(x,21,5,1,i%2?cream:roofs[region][2]);
        }
        box(2,10,35,1,burn);box(4,32,32,2,'ffcf91');
    }
}
sheet('village-props',40,48,8,5,scenery);
function surface(type,region){
    const grass=[
        ['82b85c','74ae54','96c965','b6d974','619c55'],
        ['74ba80','69b282','87c787','abe58f','59a272'],
        ['bfaf5e','b2a455','d6be62','e9d579','a4994d'],
        ['73a185','68967e','87b395','add198','528675'],
        ['8db779','7bae74','a0c884','cddd88','689b72']
    ][region];
    if(type===0){
        box(0,0,64,64,grass[0]);
        for(let i=0;i<160;i++){
            let x=roll(64),y=roll(64),n=1+roll(2);
            box(x,y,roll(5)+1,1,grass[n]);if(i%6===0){box(x+1,y-1,2,1,grass[n]);put(x+3,y-2,grass[n]);}
            if(i%12===0){box(x,y,3,1,grass[4]);put(x,y-1,grass[3]);put(x+2,y-2,grass[3]);}
        }
    }
    if(type===1){
        const p=[['e7b87b','d5a46e','f6ce91'],['e8c88c','dab47b','ffdf9e'],['df9d63','cd8955','efb979'],['ccad88','ba9a78','e2c9a1'],['e0b492','d4a583','f5cea0']][region];
        box(0,0,64,64,p[0]);
        for(let i=0;i<65;i++){let x=roll(64),y=roll(64);box(x,y,roll(5)+1,1,p[1+roll(2)]);if(i%6===0)box(x,y+1,3,1,p[2]);}
    }
    if(type===2){
        box(0,0,64,64,'a88e79');
        for(let j=0;j<64;j+=8)for(let i=-8;i<64;i+=16){
            let x=i+(j%16?8:0);
            box(x,j,15,7,roll(2)?'d5bb99':'cbb096');box(x+1,j,13,1,'e3c8a4');
            box(x+2+roll(7),j+2+roll(4),3,1,'c6a88d');
        }
    }
    if(type===3){
        box(0,0,64,64,'3387a1');
        for(let i=0;i<65;i++){
            let x=roll(64),y=roll(64);box(x,y,roll(12)+2,2,roll(2)?'378fa8':'2b7e9d');
            if(i%4===0){box(x,y,5,1,'70c6d0');box(x+5,y-1,3,1,'b4ecda');}
        }
    }
    if(type===4){
        box(0,0,64,64,burn);
        for(let i=0;i<64;i+=8){
            box(i,0,7,64,roll(2)?'c87c47':'d28c52');box(i,0,1,64,'f5ac62');
            for(let j=0;j<6;j++)box(i+1+roll(5),roll(64),1,roll(10),'b56944');
        }
    }
    if(type===5){
        box(0,0,64,64,'9c8c8e');
        for(let y=0;y<64;y+=16)for(let x=0;x<64;x+=16){
            box(x,y,15,15,roll(3)?'bcaa9c':'c3b1a3');
            box(x,y,15,1,'deccb2');box(x,y,1,15,'d2baa4');
            box(x+2+roll(8),y+2+roll(10),3,1,'b5a193');
        }
    }
}
sheet('village-surfaces',64,64,6,5,surface);

// 24 x 34 sprite on the same doubled 48 pixel grid as the fallback hero.
// The brow, hair part and white beard identify the same host in every town.
function master(style){
    const face=[
        '.........kkk..kkk.......',
        '......kkkwwskkwwskk.....',
        '....kkwwsswwwwskwwsk....',
        '...kswwwwwsswwskwskk....',
        '..kssssswwwwsswwsswwk...',
        '..kswwwwwwsssssswwssk...',
        '.kswwwssskbbbbbbksswsk..',
        '..ksssskbtffffffffbssk..',
        '.kswsskbfffffffffffbsk..',
        '..kswkbffttfffffttffbk..',
        '..ksskffwwwsffffswwwfk..',
        '...kkbfsbbbwwffwwbbbfk..',
        '..kftbffkekfffffkekffk..',
        '..kbbtffkkkffltfkkkftk..',
        '...kfttffffftfftffftsk..',
        '....kssftttbbbbtttfsk...',
        '....kswsbswwwwwwsbswk...',
        '.....kswwwwsbbsswwwsk...',
        '......ksswfbtttbfwsk....',
        '.......kswwwwwsswwk.....',
        '........kkwwwwwwsk......',
        '..........kkwwwkk.......',
        '............kkk.........'
    ];
    const cloth=[
        ['153950','236278','499398','662e45','a64c5e'],
        ['75687e','c3c1cd','fff6e6','225466','35807e'],
        ['364139','596239','87974d','966e48','f3cd8e'],
        ['23345b','37558e','678ac5','64344d','984562'],
        ['5c2939','a03e35','d96134','3a465d','4a7a83'],
        ['422c59','774481','ac6db3','234d5a','367c80']
    ][style], [dark,mid,light,coat,fold]=cloth;
    const colors={k:'251f34',s:'b0aabd',w:'fffdf2',b:'864440',t:'e18754',f:'f8ad70',l:'ffe09e',e:'fffcdf'};
    const x=11,y=6;
    for(let a of [x+5,x+13]){
        box(a,y+29,6,8,ink);box(a+1,y+31,4,5,burn);box(a+1,y+34,4,1,wood);
    }
    for(let i=0;i<15;i++){
        let d=7+Math.min(4,i);
        box(x+12-d,y+18+i,2*d,1,ink);box(x+13-d,y+18+i,2*d-2,1,dark);
        box(x+15-d,y+18+i,2*d-6,1,mid);
    }
    box(x+5,y+21,14,13,ink);box(x+6,y+22,12,11,coat);box(x+9,y+22,6,10,fold);
    box(x+11,y+23,1,10,gold);box(x+5,y+27,14,2,burn);box(x+10,y+26,4,4,gold);box(x+11,y+27,2,2,oak);
    for(let hand of [2,17]){
        box(x+hand,y+21,5,10,ink);box(x+hand+1,y+22,3,6,style===1?light:fold);
        box(x+hand+1,y+27,3,1,gold);box(x+hand+1,y+28,3,2,colors.f);
    }
    for(let i=0;i<10;i++)for(let a of [i,22-i]){
        let b=y+18+Math.floor((9-i)/2);
        const top=y+17+Math.max(0,5-i);
        box(x+a,top,2,b-top+6,ink);box(x+a,top+1,2,b-top+4,dark);
        box(x+a,top+2,2,b-top+2,mid);
        box(x+a,b+3,2,1,style===2?gold:light);
    }
    if(style===2){oval(x+12,y+12,12,12,ink);oval(x+12,y+12,11,11,mid);oval(x+12,y+12,10,10,gold);}
    face.forEach((line,j)=>[...line].forEach((char,i)=>{
        if(colors[char]&&(style!==2||j>6||Math.abs(i-12)+6-j<8))put(x+i,y+j+2,colors[char]);
    }));
    box(x+8,y+21,2,2,colors.w);box(x+16,y+21,2,2,colors.w);
    if(style!==1){
        oval(x+13,y+25,2,2,burn);oval(x+13,y+25,1,1,gold);put(x+13,y+24,cream);
    }
    if(style===1||style===4){
        box(x+15,y+22,8,9,ink);box(x+16,y+23,6,7,'a73636');box(x+16,y+23,5,1,cream);
        box(x+18,y+25,3,1,gold);box(x+19,y+28,3,2,colors.f);
    }
    if(style===2||style===5){
        box(x+22,y+14,3,23,ink);box(x+23,y+13,1,23,wood);oval(x+23,y+12,3,3,burn);
        oval(x+23,y+12,2,2,gold);put(x+23,y+12,style===5?'82e4ec':oak);box(x+21,y+28,3,2,colors.f);
    }
}
sheet('village-keepers',48,48,6,1,master,2);

// Townhouses have a continuous shop front, a row of attic windows and a parapet.
function city(kind,tint){
    const p=roofs[tint];
    lodge(kind,tint);
    for(let y=0;y<38;y++)for(let x=0;x<80;x++)put(x,y,null);
    for(let x of [5,69]){
        box(x,29,6,48,ink);box(x+1,30,4,46,'bd8667');
        for(let y=31;y<75;y+=4)box(x+1,y,4,3,'f2bb82');
    }
    box(7,14,66,24,ink);box(8,14,64,22,p[1]);
    for(let y=16;y<36;y+=3)for(let x=8;x<68;x+=6)
        box(x+(y%2)*2,y,5,2,roll(4)?p[2]:p[1]);
    for(let x=12;x<68;x+=15)windowPane(x,19);
    for(let y of [13,34]){
        box(4,y,72,5,ink);box(5,y+1,70,2,wood);box(5,y+1,70,1,cream);
    }
    if(kind===0||kind===2){
        chimney(15,4);
        slope(40,6,35,7,6,p);
    }else{
        box(5,7,70,7,ink);box(6,8,68,5,p[1]);
        for(let i=6;i<73;i+=8)box(i,9,4,3,p[3]);
        for(let x of [6,69]){box(x,4,5,8,ink);box(x+1,5,3,6,gold);}
    }
    if(kind===2||kind===3)gable(40,1,14,p);
    for(let x of [13,51]){
        box(x,41,16,2,burn);
        for(let i=0;i<5;i++){
            box(x+i*3,43,3,6,i%2?cream:p[3]);
            box(x+i*3,48,3,2,i%2?wood:p[1]);
        }
    }
}
sheet('village-shops',80,80,4,5,city);

// 12 logical pixels per walkable tile. Keep the album, player and keeper
// as separate actors. The woodwork frames their actual interaction points.
function hall(region){
    const p=roofs[[1,3,0,3,2][region]];
    box(0,0,204,144,'70404a');
    for(let y=24;y<144;y+=6)for(let x=-16;x<204;x+=32){
        const a=x+(y%12?16:0);
        box(a,y,31,5,roll(2)?'b66c51':'af6249');box(a,y,30,1,'cc8057');
        box(a+roll(17),y+2,roll(14),1,'995347');put(a+2,y+3,'814643');
    }
    box(0,0,204,25,burn);box(2,3,200,18,'dc995f');
    for(let x=2;x<204;x+=7)box(x,3,1,18,'bf794e');
    for(let y of [0,22]){box(0,y,204,4,ink);box(1,y+1,202,2,oak);box(1,y+1,201,1,wood);}
    for(let x of [1,50,76,112,139,197]){
        box(x,1,6,28,ink);box(x+1,1,4,26,oak);box(x+1,1,1,26,wood);
        for(let y of [3,22]){box(x-1,y,8,3,burn);box(x,y,6,1,gold);}
    }
    for(let x of [61,89,121,179]){
        box(x-2,3,18,19,burn);box(x,4,14,16,navy);box(x+1,5,12,13,'76b6c3');
        for(let i=0;i<4;i++)box(x+1+i*3,14+roll(2),3,3,'438572');
        box(x+2,8,5,2,'e2f8d8');box(x+7,11,6,1,'c1f0dc');
        box(x+6,5,2,14,burn);box(x,11,14,1,burn);
        box(x-3,19,20,3,ink);box(x-2,19,18,1,cream);
        for(let a of [x-2,x+12]){box(a,4,4,15,p[1]);box(a,5,2,11,p[3]);box(a,13,4,2,gold);}
    }
    for(let x of [8,149]){
        box(x,2,24,24,ink);box(x+1,3,22,22,burn);
        for(let y=4;y<23;y+=7){
            for(let i=2;i<21;i+=3){
                let h=3+roll(3);
                box(x+i,y+5-h,2,h,roofs[roll(5)][3]);put(x+i,y+4,gold);
            }
            box(x+1,y+5,22,1,wood);
        }
    }
    for(let x of [1,198]){box(x,24,5,120,burn);box(x,24,2,119,oak);}
    function rug(x,y,w,h){
        box(x,y,w,h,ink);box(x+1,y+1,w-2,h-2,p[0]);box(x+3,y+3,w-6,h-6,gold);
        box(x+4,y+4,w-8,h-8,p[2]);box(x+6,y+6,w-12,h-12,p[1]);
        for(let i=x+7;i<x+w-5;i+=6)for(let j of [y+4,y+h-5])put(i,j,cream);
        for(let a of [x+5,x+w-6])for(let b of [y+5,y+h-6]){oval(a,b,2,2,gold);put(a,b,p[0]);}
    }
    rug(70,39,52,80);
    for(let y=70;y<106;y+=2){
        const d=17-Math.abs(y-87);
        box(96-d,y,d*2+1,2,p[2]);put(96-d,y,gold);put(96+d,y,gold);
    }
    oval(96,87,7,7,p[0]);oval(96,87,5,5,gold);oval(96,87,4,4,p[1]);
    for(let i=0;i<5;i++){box(96-i,83+i,i*2+1,1,cream);box(96-i,91-i,i*2+1,1,cream);}
    for(let x of [79,112]){
        box(x,36,3,15,burn);box(x-2,49,7,3,ink);
        box(x-3,30,9,9,ink);box(x-2,31,7,7,gold);box(x,31,3,5,cream);
        box(x-4,29,11,2,oak);box(x-2,27,7,2,burn);
    }
    box(22,2,25,35,ink);box(23,3,23,33,gold);
}
sheet('village-halls',204,144,5,1,hall);
