
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Collections.Generic;
using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
public class WatchLog:Form {
protected override bool ShowWithoutActivation{get{return true;}}
[DllImport("user32.dll")]static extern bool SetProcessDPIAware(); 
// Reuse one local OCR engine. The live loop and the offline importer share it.
static OcrEngine reader;
// Protected by readerGate. Reuse fixed-size input buffers for frequent OCR regions.
static readonly Dictionary<int,byte[]> inputs=new Dictionary<int,byte[]>();
static readonly System.Threading.SemaphoreSlim readerGate=new System.Threading.SemaphoreSlim(1,1);
static async Task<string> ReadDigits(Bitmap img,bool lines=false){
 await readerGate.WaitAsync().ConfigureAwait(false);
 try{
if(reader==null||requested!=opt.lang){requested=opt.lang;reader=requested==""?null:OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(requested));if(reader==null)reader=OcrEngine.TryCreateFromUserProfileLanguages();languageUsed=reader==null?"不可用":reader.RecognizerLanguage.LanguageTag;}
 if(reader==null)throw new Exception("请在 Windows 安装中文 OCR 语言包");
 int w=img.Width,h=img.Height;
 int bytes=checked(w*h*4);
 byte[] bgra;
 if(!inputs.TryGetValue(bytes,out bgra)){
  bgra=new byte[bytes];
  if(bytes<=1120000){while(inputs.Count>=14||inputs.Keys.Sum()+bytes>5800000)inputs.Remove(inputs.Keys.First());inputs[bytes]=bgra;}}
 var block=img.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 try{
 if(block.Stride==w*4)Marshal.Copy(block.Scan0,bgra,0,bgra.Length);
 else for(int y=0;y<h;y++)Marshal.Copy(block.Scan0+y*block.Stride,bgra,y*w*4,w*4);
 }finally{img.UnlockBits(block);}
 using(var writer=new DataWriter()){
 writer.WriteBytes(bgra);
 using(var b=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Premultiplied)){
 var op=reader.RecognizeAsync(b);
 var tcs=new TaskCompletionSource<OcrResult>(TaskCreationOptions.RunContinuationsAsynchronously);
 op.Completed=(done,status)=>{try{tcs.TrySetResult(done.GetResults());}catch(Exception ex){tcs.TrySetException(ex);}};
 var result=await tcs.Task.ConfigureAwait(false);
if(lines)return string.Join("\n",result.Lines.SelectMany(l=>l.Words).GroupBy(word=>(int)Math.Round(word.BoundingRect.Y/24)).Select(g=>string.Join(" ",g.OrderBy(word=>word.BoundingRect.X).Select(word=>word.Text)))); return string.Join(" ",result.Lines.SelectMany(l=>l.Words).OrderBy(q=>q.BoundingRect.X).Select(q=>q.Text));}}
 }finally{readerGate.Release();}}
// The returned workspace is reused only for the duration of the current synchronous scan.
[ThreadStatic]static int[] scratch;
static int[] Pixels(Bitmap b){
 int w=b.Width,h=b.Height,sz=w*h;
 if(scratch==null||scratch.Length<sz)scratch=new int[Math.Max(sz,48000)];
 var block=b.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 try{if(block.Stride==w*4)Marshal.Copy(block.Scan0,scratch,0,sz);
 else for(int y=0;y<h;y++)Marshal.Copy(block.Scan0+y*block.Stride,scratch,y*w,w);}
 finally{b.UnlockBits(block);}return scratch;}

// Synchronous detectors consume just their own patch. Never retain these per-thread rows across awaits.
[ThreadStatic]static int[] rowA,rowB,offsets,weights;
static int Mix(int a,int b,int t){
 int u=256-t;
 return (int)((((uint)(a&0xff00ff)*u+(uint)(b&0xff00ff)*t)>>8)&0xff00ff) |
        ((((a&0xff00)*u+(b&0xff00)*t)>>8)&0xff00);}
static int[] Patch(Bitmap b,int x,int y,int w,int h,int W,int H,int first=0,int end=-1,int step=1){
 double z=Math.Min(b.Width/1920.0,b.Height/1080.0);
 int left=(int)Math.Round(b.Width/2+(x-960)*z),top=(int)Math.Round(b.Height/2+(y-540)*z);
 int width=(int)Math.Round(w*z),height=(int)Math.Round(h*z);
 if(left<0||top<0||left+width>b.Width||top+height>b.Height||width<2||height<2){
  using(var c=Crop(b,x,y,w,h,W,H))return Pixels(c);}
 return SampleRect(b,left,top,width,height,W,H,first,end,step);
}
static Bitmap TextTile(Bitmap b,int left,int top,int width,int height,int W,int H){
 var p=SampleRect(b,left,top,width,height,W,H,0,H,1);
 for(int i=0;i<W*H;i++)p[i]|=unchecked((int)0xff000000);
 var tile=new Bitmap(W,H);
 var block=tile.LockBits(new Rectangle(0,0,W,H),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 try{if(block.Stride==W*4)Marshal.Copy(p,0,block.Scan0,W*H);
 else for(int j=0;j<H;j++)Marshal.Copy(p,j*W,block.Scan0+j*block.Stride,W);}
 finally{tile.UnlockBits(block);}
 return tile;
}
static int[] SampleRect(Bitmap b,int left,int top,int width,int height,int W,int H,int first,int end,int step){
 if(end<0)end=H;
 if(scratch==null||scratch.Length<W*H)scratch=new int[Math.Max(50000,W*H)];
 if(width==W&&height==H){
  var src=b.LockBits(new Rectangle(left,top,width,height),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
  try{for(int j=first;j<end;j+=step)Marshal.Copy(src.Scan0+j*src.Stride,scratch,j*W,W);}
  finally{b.UnlockBits(src);}
  return scratch;
 }
 if(rowA==null||rowA.Length<width){rowA=new int[width];rowB=new int[width];}
 if(offsets==null||offsets.Length<W){offsets=new int[W];weights=new int[W];}
 for(int i=0;i<W;i++){
  int q=Math.Max(0,((2*i+1)*width*128)/W-128);
  offsets[i]=Math.Min(q>>8,width-2);weights[i]=Math.Min(q-(offsets[i]<<8),256);}
 var bits=b.LockBits(new Rectangle(left,top,width,height),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 try{
  for(int j=first;j<end;j+=step){
   int q=Math.Max(0,((2*j+1)*height*128)/H-128),iy=Math.Min(q>>8,height-2),v=Math.Min(q-(iy<<8),256);
   Marshal.Copy(bits.Scan0+iy*bits.Stride,rowA,0,width);
   if(v!=0)Marshal.Copy(bits.Scan0+(iy+1)*bits.Stride,rowB,0,width);
   for(int i=0,k=j*W;i<W;i++,k++){
    int a=offsets[i],u=weights[i];
    int p=u==0?rowA[a]:Mix(rowA[a],rowA[a+1],u);
    scratch[k]=v==0?p:Mix(p,u==0?rowB[a]:Mix(rowB[a],rowB[a+1],u),v);}
  }
 }finally{b.UnlockBits(bits);}
 return scratch;
}
// Any valid title contains at least 12 consecutive rows of 15+ bright glyph pixels.
// Check every sixth row before doing the full colour/shape comparison and OCR.
static bool MayHaveTitle(Bitmap b){
 int[] rgb=Patch(b,600,350,720,220,360,110,0,110,6);
 int whiteRows=0,yellowRows=0;
 for(int y=0;y<110;y+=6){
  int white=0,yellow=0;
  for(int x=y*360;x<(y+1)*360;x++){
   int p=rgb[x],r=(p>>16)&255,g=(p>>8)&255,blue=p&255;
   if(r>200&&g>200&&blue>200)white++;
   if(r>145&&g>90&&blue<125&&g>blue+40)yellow++;}
  whiteRows=white<10?0:whiteRows+1;yellowRows=yellow<10?0:yellowRows+1;
  if(whiteRows>=2||yellowRows>=2)return true;
 }return false;
}
static class Templates{
 public static readonly byte[][][] Digits=Enumerable.Range(0,10)
  .Select(d=>model.Where(m=>m[0]=='0'+d).Select(m=>Convert.FromBase64String(m.Substring(1))).ToArray()).ToArray();
 public static readonly int[] Counts=Enumerable.Range(0,256).Select(x=>{int n=0;for(;x!=0;x&=x-1)n++;return n;}).ToArray();
}
[ThreadStatic]static Dictionary<string,char> boardGlyphs;
static char BoardDigit(string key){
 if(boardGlyphs==null)boardGlyphs=new Dictionary<string,char>(256);
 char value;
 if(boardGlyphs.TryGetValue(key,out value))return value;
 value=Decode(key,43,2);
 if(boardGlyphs.Count>=256)boardGlyphs.Clear();
 boardGlyphs[key]=value;return value;
}
static char Decode(string glyph,int limit,int margin){
 var bits=Convert.FromBase64String(glyph);
 int best=999,second=999;char digit='?';
 for(int i=0;i<10;i++){
  int score=999;
  foreach(var pattern in Templates.Digits[i]){
   int sum=0;
   for(int k=0;k<bits.Length&&sum<score;k++)sum+=Templates.Counts[bits[k]^pattern[k]];
   if(sum<score)score=sum;
   if(score==0)break;}
  if(score<best){second=best;best=score;digit=(char)('0'+i);}
  else if(score<second)second=score;}
 return best>limit||second-best<margin?'?':digit;
}


static Bitmap CleanText(Bitmap c,int mode){
 int w=c.Width,h=c.Height,sw=w+48,sh=h+12;
 Bitmap dest=new Bitmap(sw,sh);
 int[] src=Pixels(c),outp=new int[sw*sh];
 for(int i=0;i<outp.Length;i++)outp[i]=-1;
 for(int y=0;y<h;y++)for(int x=0;x<w;x++){
 int pix=src[y*w+x],r=(pix>>16)&255,g=(pix>>8)&255,b=pix&255;
 bool on=mode==2?r>160&&b>150&&g>160:mode==1?g>155&&b>150:r>153&&g>153&&b>153;
 if(on)outp[(y+6)*sw+x+12+(mode==0||mode==1?y/4:0)]=unchecked((int)0xff000000);}
 var destBits=dest.LockBits(new Rectangle(0,0,sw,sh),System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 try{Marshal.Copy(outp,0,destBits.Scan0,outp.Length);}finally{dest.UnlockBits(destBits);}
 return dest;}


static Bitmap Crop(Bitmap b,int x,int y,int w,int h,int width,int height){
 Bitmap result=new Bitmap(width,height);
 using(var g=Graphics.FromImage(result)){
 double z=Math.Min(b.Width/1920.0,b.Height/1080.0);
 g.DrawImage(b,new Rectangle(0,0,width,height),new Rectangle((int)Math.Round(b.Width/2+(x-960)*z),(int)Math.Round(b.Height/2+(y-540)*z),(int)Math.Round(w*z),(int)Math.Round(h*z)),GraphicsUnit.Pixel);}
 return result;}
static int[] cols={714,770,826,913,1012,1112};
static string Shape(bool[,] a,int l,int t,int r,int bot,int w,int h){
 var data=new byte[(w*h+7)/8];
 for(int y=0;y<h;y++)for(int x=0;x<w;x++){
 int index=y*w+x;
 if(a[l+(int)((x+.5)*(r-l)/w),t+(int)((y+.5)*(bot-t)/h)])data[index/8]|=(byte)(1<<(index%8));}
 return Convert.ToBase64String(data);}
static int Dist(string a,string b){
 var m=Convert.FromBase64String(a);var n=Convert.FromBase64String(b);int sum=0;
 for(int i=0;i<m.Length;i++)for(int v=m[i]^n[i];v>0;v&=v-1)sum++;
 return sum;}
static System.Collections.Generic.List<string> Glyphs(Bitmap b,int col,int row){
 int w=col<3?50:86;
 var glyphs=new System.Collections.Generic.List<string>();
 using(var c=Crop(b,cols[col]-w/2,224+row*62-13,w,26,w,26)){
 int[] px=Pixels(c);var a=new bool[w,26];int left=-1,t=26,bot=0;
 for(int x=0;x<=w;x++){
 bool any=false;
 if(x<w)for(int y=0;y<26;y++){
 int p=px[y*w+x];if(((p>>16)&255)>=142 && ((p>>8)&255)>145){
 a[x,y]=true;any=true;t=Math.Min(t,y);bot=Math.Max(bot,y+1);}}
 if(any && left<0)left=x;
 if(!any && left>=0){
 if(bot-t>=8){
 int count=(int)Math.Round((x-left)/10.5);count=Math.Max(1,count);
 for(int k=0;k<count;k++)glyphs.Add(Shape(a,left+(x-left)*k/count,t,left+(x-left)*(k+1)/count,bot,10,14));}
 left=-1;t=26;bot=0;}
 }}return glyphs;}
static string Title(Bitmap c,int mode){
 int w=c.Width,h=c.Height;var rgb=Pixels(c);var a=new bool[w,h];int[] ys=new int[h];int[] xs=new int[w];
 for(int y=0;y<h;y++)for(int x=0;x<w;x++){
 int pix=rgb[y*w+x],r0=(pix>>16)&255,g=(pix>>8)&255,b=pix&255;
 if(mode==1?r0>160&&g>105&&b<110&&g>b+60:r0>214&&g>214&&b>214){a[x,y]=true;ys[y]++;}}
 int top=0,end=0,s=0;
 for(int y=0;y<=h;y++){if(y==h||ys[y]<w/24){if(y-s>end-top){top=s;end=y;}s=y+1;}}
 if(end-top<12)return "";
 for(int x=0;x<w;x++)for(int y=top;y<end;y++)if(a[x,y])xs[x]++;
 int l=Array.FindIndex(xs,v=>v>1),r=Array.FindLastIndex(xs,v=>v>1)+1;
 if(l<0||r-l<16)return "";return Shape(a,l,top,r,end,64,20);}
static string[] model={"2/Pj33+HAAQcPPHjw4MP///8H","6cMCBAwd8+Oeff84f7rx//OAB","2/Pjn/+OAAw8ffPjw4cP///sP","18P////zwww8//PDDDz/88MMP","44MEHH37cMeecc8f9/z9wwAED","18P/////www8//PDDDz/88AMP","2/Pj3/+HAAwcPPPjw4cP///8H","0/Pj3/+GHH3744Ycffrj//uEB","3/Pj3/+GA88cff8Affvj//uEB","3/Pz33/HA8ccPP/ANfvx///EB","0ePj33GCDDT744IMPfthh//kD","8/Pj3/+GH++eff88ffvj//uEB","8/Pjn/+GO++eff44ffvj//uED","0/Pj3/+GHH3744Ycffvh//uEB","8+Pjnn2PO8ccPP84Z/rh//uEB","48OGHH3/MOXfcccf9/z9wwAEH","0ePDnvMEGH3zwwQcfbLjh/vMH","48MGHH3/8OWecccf9/z9wwAEH","7////P3DAwQMPPHjgwQMPPjgA","2fPz///PAgw8ffHz48MH///8P","5/v333wF3/Pfff8ADfvx//vAB","3/Pjv/+OA44cffsAbfrj//uED","68ODBBw/++Pf//4cffvj//uEB","3/Pjvv+OA448ffsAb/rj//uMD","7////P3jgwQcHHHDwwIMHHjgA","8+Pjnn2PO8ccPP84d/rh//uEB","3/Pjvv+OA448ffvgb/rj//uMD","18P/////www8//PDDDz/88MMP","0ePjnn+OHH3744Ycf7px//OAB","5/vnnnwN3/Pf//4YDfvj//uEB","9/Pjn/+GHP+6///4DBw88eOAA","7////P/DggQcHHHDwwQMPHngA","0fPj33OGDDz744IMPfth//sAA","3/Pj3/+GA88cff/gffvj//uEB","7////P/jggQcHHHDwwIMPHngA","14PP///nggw8++OCDDz744IMD","5/vnnnwP++Pf//4ADfvj//uEB","7////P3DAwQMPPHjgwQcPPjgA","48MCDDz78uOOOO+f8/z844AAD","9ePjnn+OHO++ff/yBAw4cOOAA","6cOCBAwd8+Oeff88d/px//OAB","44MEHH37cceecc8b9/z9wwAEH","5/PnnnwNu+Oeff8AD/rx//uAB","9ePjn33GHP+eff/6BAwccOGAA","2/Pj33+HAAQcPPHjw4cP///8H","8fPjnn3HO+cMPP84ddrx//uEB","3+Pjnn3PA4YcPPuAZ/rx//uEB","5/vnnnwF3/Pf//4ADfvj//uEB","48MGHH3/MOXfcccf9/z9wwAEH","0ePjn33GHH3744Ycf/px//OAB","1wP////PAAw888MADDzzwwAMP","7////P3DAwQMPPHjgwQcPPDgA","5/vvvvwP++Oe//4AD/rj//uEB","9/Pj3/+GHH/7///4BBw8eePAA","8/Pj33+HH+eeff8cdfvj//vEB","0ePjnvMEGH3zwwQcfbLjh/vMH","5/vnn3wF3/Pf//4ADfvh//uEB","44MCDDz7cMOOMM+f9/z8wwAAD","7////P/jgwQcHHHDwwIMHHjgA","0+Pjv/+EHH3zwwQcf/Lj//OED","8/Pz33+HH+eeff8cNfvh//vEB","68OCDBw/++Oe//4cffrj//uEB","6+ODBgw9+/Pfff4cffvh//uEB","VDDN8/njwc+yMMX7+/vhz7IwZZxjGmHNmjBljGMYYM2bGGGMcxxwzY8aYcwzjnDNzxowDDGOMMTFmjAEMY4yxMWaMAQxjjPExJowBhmHO8TA2zAGGMf7wGDbGAIYxfnAYFsYAhjFmcBgexgDHMWcwGB7mAMM4YzAIDmYMwxhjMAAPYwzDGGMwAA9jjsMcYxgMB+OHwY9hGA4Hw4PBhyEYDg==","D4B/8+PnDj//gP/78+POf/+A4Dhw4cB4MYDgGDDg4DA5wOAcOHDgMDnAcBw4cOA4OMBwHDhwcDgYwnAMHDhwGBziOAwcOHAcHOI4fP34MBwcYjh8/fv6DAxzOgQMH/oMDHMeBAwf+gwMcx4EDB4aDAQzHgAEDh8MBDuPAgQPHwQGO48CBA8PBAc7jwIABw+EA/+HnwJ/j4AD/8OfAn+PgAA==","Rjhl8/vz4Y8yGGX7+/PhjzIYZZxjGmGPmxhhjGMYYY2bGGGMcx5hjZsaMcwzjjGNjZowDDGOMY2NmjAEMY4zhMWaMAY5jjOExNswBhmHO4TAyxgGGMf7gMDLGAIYxfuAQG8YAhjFmYBgb5gDDMCZwGAtmAMM4IzAYD2MMwxgjMAAPYwzDGDMwAAdjjMMYMzAMB+OHwY8xGAyH4YfBjzEYDA=="};
static string[] Board(Bitmap b){
 using(var c=Crop(b,310,155,856,350,428,175)){
 int bright=0;
 for(int x=8;x<418;x+=10){var p=c.GetPixel(x,9);if(p.R>157&&p.G>157&&p.B>157)bright++;}
 if(bright<30)return null;
 var levels=new int[5];int blue=0;
 for(int j=0;j<5;j++){
 var samples=new System.Collections.Generic.List<int>();
 for(int x=150;x<421;x+=4){
 var p=c.GetPixel(x,34+31*j);if(p.B>p.R+40 && p.G>p.R+30){samples.Add(p.G+p.B);blue++;}}
 if(samples.Count<32)return null;
 samples.Sort();levels[j]=samples[samples.Count/2];}
 int row=Array.IndexOf(levels,levels.Max());
 if(levels.Max()-levels.OrderByDescending(i=>i).Skip(1).First()<23)return null;
 var result=new string[6];
 for(int i=0;i<6;i++){
 string v="";
 foreach(var g in Glyphs(b,i,row)){
 char digit=Decode(g,33,3);if(digit=='?')return null;v+=digit;}
 if(v.Length==0||v.Length>(i<3?3:6)||v.Length>1&&v[0]=='0')return null;result[i]=v;}
 return result;}}
static int Diff(string s,char id){return s.Length==0?9999:Dist(s,model.First(m=>m[0]==id).Substring(1));}

static readonly byte[] victory=Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQABAAAA8MIAPAAAKDPAAAAAAAyAAAAD1BwAEAHz/YAcBAF8M+EcCAAQDMJAAAMEADCQAeDSACwkAjz+gRAIAAAMkkAAAwIAIJACAMBACCAAQDIAAAiCEAyCAAMz8Dwg4AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
static bool WinBanner(Bitmap b){
 int[] p=Patch(b,730,395,460,260,46,26);int common=0,gold=0,total=0;
 for(int n=0;n<1196;n++){
 int c=p[n],r=(c>>16)&255,g=(c>>8)&255,v=c&255;
 bool hit=r>195&&g>145&&v<150&&g>v+45;
 if(hit)gold++;
 if((victory[n>>3]&(1<<(n&7)))!=0){total++;if(hit)common++;}
 }
 return common*100>total*68&&common*100>gold*63;
}
static async Task<int> Outcome(Bitmap b,bool rank){
 if(!rank&&WinBanner(b))return 1;
 if(!rank&&!MayHaveTitle(b))return 0;
 using(var c=rank?Crop(b,50,180,300,70,300,70):Crop(b,600,350,720,220,360,110)){
 if(rank){
 using(var line=Crop(b,485,848,925,15,180,3)){
 int dark=0;for(int x=0;x<180;x++)if(line.GetPixel(x,1).R<40)dark++;
 if(dark<125)return 0;}}
 var yellow=rank?"":Title(c,1);var white=Title(c,0);
 if(yellow.Length!=0&&Dist(yellow,"jjs8/vz4c+yOG37+/Phz7IYZf37++HNuxhl3GMa4M2bGGWMcxpgzZsaYcxznnDNnxpxzDOecM3PmjDMMY4wzc2aMAwxjjLEzZowBjGOMsTFmjAGOY4yxMXbMAY5jzPExNswBhnPO8TA2zgGGcf7wODfGAYYx/vAYP8YAxjF+cBgb5gDGMXZwGBvmAMcxdnAYG+YAwzl3MBgfZwDDODcwGA==")<150)return 1;
 if(Diff(yellow,'V')<230||Diff(white,'R')<225)return 1;
 if(Diff(white,'D')<235)return 2;
 if(yellow==""&&white=="")return 0;
 int match=Chinese(yellow);if(match==1)return 1;
 match=Chinese(white);if(match>0)return match;
 string text=(await ReadDigits(c)).Replace(" ","").ToUpperInvariant().Trim('!','！','。');
 if(text=="胜利"||text=="勝利"||text=="VICTORY")return 1;
 if(text=="战败"||text=="戰敗"||text=="失败"||text=="失敗"||text=="DEFEAT")return 2;
 if(text=="平局"||text=="DRAW")return 3;return 0;}}

static string[] words={"XAADgAQD4AfD8j+EB/P/z8PyP5wH8//DwHI/jAQwP8PAcz/9/AA/w8BzP/38AD/Dw/O//f/z/8/D87+EB/P/z8Bz/4AEAD/DwHA/gAYAP8PAcj/8/wD/w8PyP/z/g//Dw/I//P/j/8/AeD+ABfM/z8A4P4AE8j/HwDg/gARwPAPAOD+ABDA8A8O/v//8AD8D/xuf//wAPwH/EAQAAAA+APw==","XAAAAOADAB+AA/mMc4P/n8QD/cR7g/+FwAMd5DiAc8HiAw/z/AR5wOIDj/P8BDng4gP/+//z/OTzAf4cH/P89HMDxgwOABxwe4DjAA8ADHg7gOP8/8A8OD/Af/z/4Hw8H+J//H/4/hwM4DnAA7zyHAxwOcIDziMMBHAd4gPEAwAEOBziAcADgAffz/w94gP8A8/n/BziAfwBwAAAAPIAfAA==","XAABwAADgB+D4n3MA4P8f4PifcwDgPwDgGJxzAAA4gOMY3P8fADiA4xjc/x8AOIDj+N9wAPD/v+MY/HAA8P+/4xh8cAAAOIDjGBxwAAD8gOP43/8PAP6B4/jf/w8AP4fjGBxwAIA7juMYHHAAwDuA4xwccADwOIDjHBxwAHg4AOAMHHAAIDgA4I7/dz4AOADgj///PwA4AP6E4/8/ADgAfg==","XAAAADACAH+AA/AMGAPwf4AD8cwYA/wBgAI45AwBgwHEAxhmDAHDAMQDH/H8AcMA4AP+OA+D/7xiA/4cB4P/vHIDhwwEAHHAcwGHAAAA+cA7AMeEQAH84DuC//w/A7zgHYBhwAGDnGAdwGHAAcGcYAzAcOAA8A4wDGAw4AI8DgAEcDhwAhgPAAU4OHADAAcABx///A8AB/ADD+f8DwAB8AA==","XBAZwAADgB+D8DzAAAP4PYAyHMwB4GEBgDIcxAAAYwGEMxzAAABjAYQzHMBwAGMRhDOf/HwAYzmEMZzAAABjAYQw3MAAAHMBhDBcwAAB8wGEMDzAEAJrDYfwHMAwAG89hDMf/H4AYzmEMBzAAQBjAYQwHMAAwGMBhBAcwAAgYAGAGBzAABBgAYAYHMBAAGEBg4wcwPAAYAH+B8/9/ABgAeA==","XAAQDDgAAH8AA/AMGAPAfYACGYQaAYYBgAIYxAwAwwDEAxhgDADDAMADDjGEAMGQwAGP8fwAYZxiAYcIBABhgGIAxwQAADDAMwLDAAAAeMAzAcGAAAOUYBuAfYAyA5BgGYBj/D2DGDAcwDDAAGAcMAzAMEAAMAw4DGAYYAAMDgAEMBhiAgAGAAQQCGAKAAcAA4gOMA8AA/gDB+f8HwAB4AA==","Y8AAeAQAA+ADwAN4H/H94APAAHh/8f/z/8D8eDgxw/P/wPx4AjHH+//A//j+McQ448OD/P4zxHzzw4P8BjPEfPPAgPhyM8T88/x88PoxxPB7/HzwfjHE4Hv8f/A+McXgPBx78A4xx8A8HHvgAzHPwBwcef3jAD+ADB/7/OPA/+A////c8+Hz+P//f8T98+H9//x/AHz6AH3wHHoAfDAADMA==","YAHAARwAAwAEAcIDzwP/hAAA4gOPh//H/APjPY2DA+f8A+McDYOb8fwD8x/8x5w4cABz+/zBzDw4AHv4HuPMPDwAO8jCY+QcH8P9wfNwZhgPw/3AezBzGAfB/+A/OHOcAOHD4A2YOfwA4OPgAdw4+ABw4Pxz4AB4AHPx/DPyBPwD+/3sOz/d/AP7/+IfH//kA/w/444F++AAHDvBhAAwwAA==","YcAAHAAAA4ABwAOcAAADgAHAAxwH4/2AAcACHAzjAcADwHwcAOMDw//AfBx44zvj/cAD/HzjOGBxw8H8AOM4cHHDwBwA4zj8c/w+GBzjOPwz/D44DOMYwDAYOzgE4x3AOBg7MATjHYA4GDvwAOMdgBwYOeAAAE8AH/g98AIA/wAP/D34YwHHgBweOxz3w4HEPB/7DP3zAPDwA+AAfHIAP+A==","YADjAAQAAAAcAGOAcAACAAwAc4DyA/8cBABxgOIABwwAA/mMAwIHj/wD+M3DAmPH/AAbwf+DMGQwAh/8BYMwcDgCDHwBgxh8G8H8YDnDmHwf4PxgHMGeMAxg42AE4c4wBHBjYAJgzzAAcHHwA3DlsAA4MPADgAjwA/g8cAGAHPAD/Dx8GOAceAAfnMQcOjnsAA//wgwfk8QAAHODBATzgAQ==","Y4AAuAAAgeABgAOYAGHA4AGAAhgMYMBgAYAAGBxgxDABgMAYDGDcMYOD/Bg4YM/z/YAD/BxgzCw5g+AcAGDMLDmAABgYYswgGYRgGBxhzGAb/PwwDGHEQAwMYjAOYMRADAxjcAJgxsAEDGNwA2APgAQMYeAjAHOAAAxg8COBw8AEDGH4IYGAYA/8fww0QQAweA+iADwyAA/wBMAAfBsAAcA==","YAOAABwAAggMAYIAxAAHDAQBwgPGAgeEAADCAYYCJYQAAMMxgwLgxwAD4z+DAzPj/ABjwP2DMHAwADH8AYGYaBgAMYBBgZgkDIMYwHDBzCAPw/zEMMDOIATBgMAeYGcgAGGCwA9gIaAAYMPABzAE4ABgwcAhgBhgADBg4DBAOHgAMGD4ECAwzAP6fYwYGxHAABmTggwEY4AMBGMBDAAbAAQ==","Y4MEDAPx/cADgwQMA/H94APDBAwD8f/z/8P//Hxxw/P/4//8fnHP+//j//x+ccx84PMADAJzzHzgcwAEAnPMfOADAAQCc8z88////f5xzPB7///9/nHM4Hv///3+cc3APAPAPAJxz8A8AfB8AnHPgBwB+PgCAB+AHAD98AOA/8AfwD/AD8Hz8H/4D4B94+H9//gHAP37wP/58AAAfHAAPcA==","YAPBwAMD/4QEAeHgA4P/xAAA4OADg//D/APz//3DA/P8A////cOb+f4D//384Zw8cwAMOADhzDw7AAQ8AmPMPDwAABwCc+QcH+P//f8wZhwP4//9/zhzHAfz//z/mHOcAAPAHAGcOfwAAeA8Acw4/AAA8DwD4AB8AgB8fAPyBHwDwB34A7+N/AP8B/IPD//wAfwD444F/+AAPAPDhABxwAA==","Y4OAAAPj/YADg4AAA+P9wAHDgAAA4wDCA8P//AzjC8P/4//8DOMY8nBzgAAA4xhwcHOAAADjGHBwO4AAAOMY/HATwAAA4xj8M////HzjGMA7///8fOMZwDgDwAQA4x2AOAPgBADjHYAcAPAcAOMPgBwAeDwCAG8ADAA8+AIA9wAGAB/gB4PHgB/AD8A/w4HEP/gCADzwAHnweAAAOHIAP+A==","YAHAYAID/xwEAOBgAgP/DAAAcHADAgWOAAPz/P8CB8/8A//8fwIw5HIADDgDgzB0MwAEGAGDMHA7gAAcAcOYfBkAAAwBw5h8H+P//HzBnjAP4//8fOHOMAQDAAwCYM8wAAOADAJw57AAAOAcAzBh8AAAcDwDgAjwAAA4eAHAHHADAA3wAHA4/APAB+AEOjnsAfwDgwQP08AEfAMDAATzgAQ==","YAHAAAAQwOAAwcAAA/H8YAPBwAAAcMBgAcHDAAJgzDCAwcOABmDMOcBhwAACYMw4OCHAAAJgzCw4EcAAAmDMJDgJwAAKYswgGADAAD5hzGAYA8AAAnDEQAwCYAACcMRADABgBAJwQsAEADAcAzAbgAQAODgDAHOAAAAcYAGBw8AGAAzgAcHAYA+AA4AEYYA4eOADAHwSAA/wGAAAPAuAAcA==","YAAA4AIAAggEACBgAgP/HAAA4HACAgWEAAAwMDMDMMUAABgwOwMww4AADBgBgZhgMAAEGAGBmHAzAgAMAMGYKBiCAAQwwswkDAMABHjhzCAMAwAMAmBmIAQBgAgDYGMgAADACAMwMaAAAGAYAbAE4AAAMBgAwBxgAAAcMABgOHgCAARwADI4zAGAAeAACZnAAHADwwwAY4AMHAOAhAAbAAQ==","Z/P//P/D//z/8//8/8P//P/z//z/w//8/AOADAPAAADx44AMe8P//P/jgAx/w//8/8OGDD/D//z/g48MD8AAAAMDn8wHw////AOHDAPD///8A4AMA8P///////3/wAADw////f/D4//AA4AMA8Djw8ADgAwD4OPDwAOADAPj4//AA4AMAfPj/8ADgAwB8OOB/AOADADgA4H8A4AMAEADAPw==","ZAP///wP///+A////gf//f4D///+B//9/AAAeAMADADiAAw5wwP//P4AHD3zg//8fgAcPPuD//x8Aj4cP8AAAAACf5wPw//8fAMKDAPj//x8AwAMA+P//H/7//z88AAAP/v//Pxz/DwcA8AAAngePBwDwAACPA4cHAHgAgI//xwMAeADAx//DAwA8AODBgf8BADwAwAGA/wAAPAAAAIA/AA==","ZCAAABoD//z/4//8HgP//P/j//weAAwA4AMCBAIADADhwwIEDgP//P/DAwQGA//8/4MPhAIADAACAw/EAgAMAAADHeQCA////AMARAID///8AwAEAgAEA4P///z+A+f/g////P8D5/+AAwAEAwHng4ADAAQDgeeBgAMABAOB44GAAwAEA8Pj/YADAAQB4+P9wAMABADwAAH4AwAEAGAAAPg==","ZAAEAYAD8//8A//8/APz/f4D//z8ADgBwAAIOBAAGADAAAwYOAP//P4AHBwcA//8fAIfDA4ADAAAAj+MBgAMAAADOcwDA//8/AMIRAMD//z8A4AEA4AAAGP7//w9g/j8c////D3D+Hw4AcAAAOAYcDgA4AAAcBwwGADgAAB4DDgcAOAAAjv8PAwAcAICH/4cDABwA4AEA+AEADgDAAAD4AA==","ZIMCBAQADABhgwIEDAAMAGMDAwQMAAwAYgMPBAAD//x+Ax+EAAAMACADHMQAAAwAAAMcRAAADAEAAwgkYAP///wDAATwAAwBg////fwADAGAAwAEAAANAYADAAQCAY8BgAMABAIDj/2EAwAEAgGPAYADAAQCAYcBgAMABAIBhwGAAwAEAgGDAYADAAQDA4P9gAMABAMBgwGAAwAEAQCAAYA==","ZAAEGBAAcAMAAAQYMABwAYAADBgwAHABgAAcGHgAcAGAABwYPAAwAYAAHBwcA/P9/AA8DAwD+/38ADoMDAAYAcAAOgwEABgAQAA7DAAAGAAAADsMAAAYAAAAOQwAABgAAAI5jAAAGAAAAhiEAAAcAQACGERAAAwDgAMIZGAD///8AwAEYAP///wDAATwAAwBg////PwADAGD///9/gAEAYA==","XAAAeAPABHAD+Ix7w/zkc8P7zHvD/OBzwjnMeMB44HPCO8/8DHjgc8I77/wMeOBzw/vv/8/87HPD+Ox7w/zsc8I4fHgAeOBzwjgMeAB84HPCO8/8BPzgccP7z/4H/OBxw/vP/4f85HACOAx7w3jscAI4DHnCeOBzwjgMecB4AHPCPAx4wHgAc8Pf7/wce8B9g5/n/Bx7gHwBgAAAAHuAPAA==","XAACAAYAPcAAAf8wB/88x4IB/zgH/4zjggHHuAHDgOPDAMf8fOHAccMC5/w84cBx4wJ//z/9zHDjg33Hg/zsOOGD8MAAcOA4cYAw4AA8cDhxwzv+DHxwHDPjn/8F/DAcO+Of/4X+OAwAcAw54c44BAJwDDrwjhwEHjAMOnAPAgQeOAQeEA8DBB/f9/8AB/4AB8/x/wAF/AAAwAADAAD8AAA==","XAAADAPABBwD8MwPg/wMHAPwzA8AfAAfgDDMDABwwB+AM+38AHDAH4Az7fwAcMAfg/BsD4P83B+AMHwPg/zcH4AwPAwAcMAfgDAMDADwwB+D8+38AfjAH4Pz7fwDfMAfgDAMDgJ8xB+AMAwPAHTAHAAwDA+AcMAcADAMDcBwAB+AGAwMgHAAH4Od/8wAcAAfg5///ABzgBwDA/P8AHMAHAA==","XAABgAIAHHAAAf2AA/A8MAAB/NgB+AAzgADEzAGBgBvCAsTkAcGAGcICZ/wMwMAZwwN8YwP83AzDAfxjA/z8DOMB4DAAcmAMYYAwMADyYARhgLIYAPpwBDPDnfwBvzAEMMAYGwO7OAAwwBgfAZsYAABgDA3AGZgAADIMDPANgAAcMgQEIA2AAB66BAQADcIAD4/8/gAM+AADj/h+AAR4AAA==","XhAEDAPAABgD8AQMA/gEGAIwxA3AMCAZgjBEDAAw4BvCMGQMADBgG8IwZYwAMGQbwjPl/AIwbBuCMDQMADBgGYIwFAwAMGAZgjAUDAB4YBmCMAwMAzhgGYPwBIwDNGQZgjPl/gIwZBkCGAQNADBgGAIYBAyAMGAZghgEDEAwABvCGAQMIDAAG8IMBQwAMCAdg8QHjAAzgBwDh/P8BDIADAA==","XAGDgAAAPGAAAf2AA4A8YAAAhJgDDAAjAgDEzAGDgDOCAETMAYCAM4ICZEQMgMARwgJj/AzA3BnDASBgAODAGMEAsDAAYEAIwYAwMADwYAxBgDAwAyggBGPAHRADJjAEIMOb/gMyMAQgQAgJgBsQBABgDAyAGxgAEDAEDCAbAAA8MAQMEAkAAD4SBIQADYAAC8oAxAAE+AADh/j+AATgAAA==","YOMATAAB4AAA4wHvwfzgA8DjA8/B//D/w+M9jcGD8P/D4zwNwZ/4/8PjP/3FnDgzwOPj/cecfDvA4+B9w5x8O8DjIw3DnHw7w/4fjcWccB/D/h/NwZxgH8P+Hf3BnuAdwB4c/cGfwA3AHBw9wZ/ADAAfnhwMf4AFgB/+Pgz/4A/D//87D+f4P8P83/uHwvx/w/wf8+YAfHgAHB/gwAAMIAA==","YABxwBACAAQAAHHAP/8MB4AAMMA7/43/gAPw5BoPzf/AA/jkAm/s/cAD++I+ZHRx4AIf/j90eDjgAh//AzB8OOIADDsPsDwcc8D+Ox2aNAxzwP85hZowBDPgf/mBzzAEOGBw+MDP8AAYcDB+wO3wAABzOx8EHPAACDP7P4Q9/gAf+f+9w3v/AB/43fzj+84ED/wN+HvDwAACDAz4GMGAAAA==","YOGAAAAA4AAA4YA4AADgAADhgHOB/GADwOGAcYGAYAOD4ZwBgYPwP4PhncGBu/A/gOOB/YG6GA+A4/AdgboYD4Dj8AGDujwPg/8M4YO6PAeD/wxxgZowB4IfDHGBm2AHgh8MNYGbYAeCHgwdgZtgAAIeDAwAH8AAA/4MDABtwAAD/w8eAcfgA8Idz7OHg3AHwhz/88ECOA/AAHngwgAcPAA==","YAAYMAADAAAAABswAAGAAAAAHzgD/cwDgAAPGAYMxAPAAfwaAgfkPcAB/g4PZ/A9wgAH/wcyMATDA8R/AzIYBOMDwA8DMxwA4+I9zwObHABj4jzFgZmYADAyGHWAzZgAMDIYNMDM2AAwMgwewMRYAAAaDA8AADgAA/sMBwAcOAAD/4yNwDg8AB4M5MzjMHYADwx8/DOw8gAMABw4GPHgAAA==","YcMACAAAeAAAwQAYwMA4AADBAHDAQBgBgMEA4MBECAPAwRhAwFwIG8PBfcDAT/w/wMOA/MJPDAOAw/gAwk8IAYDDAMDBTwgBgMcI4MDPGAGD/xxgwMUQAYAPCHDARZABgA4INMBEsAAADggWwAzgAAAOCQ4AcOADwA4JDwDA8APADwkfAMGYA8P9jbCAgwwEAAxh4GMCBDwABBnAIYAAHAA==","YABg4AADhAAAADJgAgzEAAAAMnAODOADAAIYMAckYCOAAxgyB2QwM4AD+BINM/h9wAAL/wWyGATAA4wfAZIUAMAABgsCmxAA4kBnjYHJGABj4P2NgMyYAGBgIMyAZMgAIDAwbsAkaAAAMBA+wAw4AAAwGR8AGBgAOBIZjIAwHAA8GxiMwjA0AB/4zNghkGAAAAw0eBhj4AAABAhwABDAAAA==","XAIBwCAD4AfD843k8/P/z8PzDex78//DwDOP/PwwP8PAM4/8/AA/w8Azj/z8AD/Dw/AM8APz/8/D88/9//P/z8Azz/38AD/DwDsMHD4AP8PAO8z18wD/w8P5/PHDg//Dw/vP/P/j/8/AO4/8ffM/z8A4DDhw8j/HwDgMPHBwPAPCPwwceDA8A8Of/8x8AD8D/5nvwDwAPwH8AAAAAAA+APw==","XAAAgDgDAB+AA/jjO4//n8QD/eOfg/+FwAOP+/yEc8HiAY/7/AR5wOIBz//8ADng4wH/gAPz/OTzAv////P89HOC4//+ABxweYBwPHsADHg5w3Dt88A8OD/D/ODj4Hw8H+O//H/4/hwMYx/8P7zyHAxwDB4fziMMBDoODh/EAwAGP44GDcADgAff//gF4gP8A8x7+ADiAfwAAAAAAPIAfAA==","XAIBxDgCAB+D8hzsGgP8P4PyHPwfg/wHgHOb/H8A4AOAc5v8fADiA4/wHGAAAOIDj/P//P/D/v+Mc/v8/8P+/4xwGjwMAOIDjHIYPDgD8gOP85zs+AP6B4/z/OHgAP4PjHIb/D4A7juMMBhgOwDuA4wwGHA7gOYDjDAYcDng4AOAOBg4OIDgA4A6GRw4AOADgxsfHDwA4AP6Hw8EHADgAfg==","XAABgzgAAHuAA/OPmAPwf4AD843cA/wfgAIb5/wDnAHAAxv3/AHDAMQD/wAEAcMA4AP///+D//ziA4///4P/vHIBxOA4AHGAcwDEeHAA+cA7AP288AH8wDuD/MXiA7zgHYBj/D+DmGAdwDBgGeEecAzAMHAc8B5wDOAwOAw8DgAEcBocDggPAAQ7H0wGAAcAA5vfxAcAB/ADDeXAAwAF8AA==","XDCc4BgDAB+D85xgPAP4PYAzHmQFwOEBgDAddBAA4gGEMBxwHADiAYQwHDAAAOIRhDAcEGPj/n2EM//8/ADiAYQwHZgAAPIBhDIePAQD8gGEMxx0HALqDYfw3DH4AO49hDP//B8A5jGEMBwYDwDiAYQwHBgMwOMBgBgcDAwg4AGAGBwMDADgAYALHAAMAOIB/8yP8AwA4AHyBGeABADgAMA==","XAAwZzgAAH8AA/DHnAPAfYACGMDOA4YBgAIawBQBgwDEAw4BxAGDAMADDwAAAMGQwgGFgYPD/bxiA4f//ABhgGIAwmAEAHDAMwDA+AwA+MAzAGDMGAO0YBuDfGH7AxhgGINz/ByCGDAMwDAwDGAcMAxAEhgEEA4YDCAaBAYEDgAEMhsEAgAGAAQZjYACAAf8A8xl/AMAAeADBDDwAwAAwAA==","Y/vzzDvg/cAD+/OMe+D94AMYM4zj4PzwA/vzjADg4/P/+/OM++D/+/wAA/D/4P/7//P/9f/g/Hzj8//0AOPgfOAzH4RA4uB88DMfhOPg/PR78/+Ec+D84HgzH4R84OHAPDMfBDzg48A/8/8En+D/gBwAH4GP4P+ADAAfwYxAI8Af///9n+D78P///P388+H/+AAccPx74H3wABwA+DAAHMA==","YAH9+zsD/wQGAP3/Owf/gAIAxI87B/3AAgJ8/B+Bw+P/Anx/34X/8fwAA4P/xf/5/wP/v//C/Dxzg/+8DOPgPDuA4xiE42A8HYBzHcfyfjgfw/8Md/A/PAzCO4w8ODu8BOI7hBw4G/wD4/+EB/gd+AAAH8Bj/Bx4AgAP4GACAPwD///8M7+H/AP//58fD//kBwIHj54F/8ADAAeBjAAxgAA==","Y/v85A/j/4AHGzbkH+P9wAMbNOQ8w4HAAxs85BDDgMAD+/zkc8P/4//7/+R/w//j//P//ATDgHBj8/z4EMOAMHIzjMBzw/z4c/P8wDvD/Pxz8/zAGMOB2DIzjcAYw4HAOjONwB/j/YA78/+AD+P/gB4AD4AFgGMAH///hAeA5wAP///ERcHDgD4ADnDc44Hg8gIMPPxwAPniAAwI8AIAHcA==","YAH8/ZgD/BweAsTl3gP+HA4CxOfOAAccBwNmYI8CB4wDA35/hwP/x/8Dvj//g//H/4P//D2DAGRzg//cQcOAMDGAcwzjw/x4O8P/jHPD/Hwbw/2EOOHAZAzjGYQccMJwDGMdhA/w/3AH8//AB/B/8AIAD8AAYA3gA//9wALwHOAD/f3wEDgd/AMCB5w4DzvMAwODjxwHy4APgQMADADzAAQ==","YcyP4AAhAeAB/f7gB+P94ADMzOAcYYDgAMzM4BhhgGCB/PzgAGGAMcBMROA74fwwMBjD+ARhgDAz+vzsCGGAKDMYwOA4YYAoO/j84AxjgGQbGMDgDGOARBsYwsAEYYDAD/j/wAPh/IAPGAHAAGGDAAcAgcBBADMAA///MGOBw8APAAIwZcGA4A8CAAx84QAwewEAAHgwAA/jAMAAcAsAAcA==","YgJkYPoAAhAOA3w9mgP+PAYDMDOPAAMIAwGwGY8AAY0DA54cDQAAz4CAygWHg/xkYYIDxDzCADQzg/80IMMAMDDDGwDgwwAoG8P9gDhjgCQMQY2AGGOCIARhjcAMMMMgA/D/wAPw/aACMEXAABjA4AIAgeAiQARgA/392BDgPPgDAAGMGDA4zAGDA4AMDzOAAYBDAwwAQwAMwBIAjAAbAAQ==","Z/v//wf//DwD+///B//8P8P7//8H//w/wAHgAwAEAD/AceODA//8P8Dh48MD//w/weHh4wP//D/DweDzAAQAA8OB5H8D//x/wQHgMwP//H/AAeADA//8fcP///8MBABxw////w/E/HAAAeADAMTgeAAB4AOAxOB5gAHgA4PE/HvAAeADw8D8e8AB4APAw8B9gAHgA4ADwHwAAeABAAPAHAA==","ZwP//D/7/HwDA//8P/v8f4MD//wf//x/wAIABAAcADnDAwYED//8PeMDB4YP//wc4wOHxgf//BzjA43jAAwAAHID3HsD//wccgHAI4P//BxwAcADg//8HDP7//+EAgAMO////cfyPAQAAPAB4DscBAAAcADgGxwEDAB4APP/jgQcADgAe/+PAAwAOAA+Df4ABAA4ABoB/AAAADwAAgB8AAA==","ZDAAggP//AwD8/z+A//8DAPz/P4ADgAPgADgIgAOAA+AwOByA//8D4HA4HID//wPg8DgOgAMAAODgOAeAAwAA4MC5A4D//w/gADgBgP//D+AAOACAAQAO4P///4D5Pw7g////gPk/DuAAOACAOTgOAAA4AMA5OAYAADgAwDg4BvAAOADg+D8G8AA4APD4PwbwADgAcADABwAAOAAwAMADAA==","ZQAAAAf7/BwDA//8A/v8HAMD//wAGAAPggOAgAAYAA/DAYHAA//8DcMBhOAD//wFwwDEcgAMAADiAMQ6AAQAAOIAzB4D//wMYgDgBwP//AxgAGADAAIABDP//f2D+xwEM//8/cP7HAAYADgBwBsMAAAAOADgDYwAAAAYAHINhAAcABgCM/2GABwAHAI7/MYADAAMAAwAeAACAAwADAB4AAA==","Z/P9/AP//AQAAGAAAAYAAYAAYDAABgADwMBgMAAGAAPBwGAwAAYAA8OAYBgD//wDwwBgGAAGAAODAGAEAAQAAYICYQAABAANgAJjgAP//B2D///8AAQADYAAYAAABCANgABgAgBEIA2AAGACAEQgDQAAYAIARCAMAABgAgBAIAwAAGACAEAgD8AAYAMDwDwPwABgAwBAIA/AAGABAEAAD4A==","Z4P//Afz/BwAAQAAABgABwEBgEAAGAAHgwGAwAAKAAeDAYBgAA4AB4MAxDAD//wFwgDEEAANAAHCAMQOAAQAAMICQAIABgAE4ABhgwP//ARj//3/AAIABGAAMAMAAwAAYAAwAQATHAAgADABgBMMABAAOACAGQwAAAAYAMAJhAAAABgAQAmEADgACABj/IQAPAAMACIMwAAcAAwAEAzAAAw=="};static int Chinese(string a){
 if(a=="")return 0;
 int min=9999;char best='?';
 foreach(string w in words){
 int d=Dist(a,w.Substring(1));if(d<min){min=d;best=w[0];}}
 return min<285?best-'X'+1:0;}

static async Task<string> TextAt(Bitmap b,int x,int y,int w,int h,int mode,int scale){
 using(var c=Crop(b,x,y,w,h,w*scale,h*scale))
 {if(mode==3)return await ReadDigits(c);using(var a=CleanText(c,mode))return await ReadDigits(a);}}

static string Norm(string s){
 return System.Text.RegularExpressions.Regex.Replace(s.ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD),"[^A-Z0-9一-鿿]","");}
static string[][] IndexLabels(string lex){
 return lex.Split('|').OrderByDescending(x=>x.Length).Select(item=>{
  var pair=item.Split('=');
  return new[]{pair[0]}.Concat(pair.Select(Norm).Where(a=>a.Length>=2)).ToArray();}).ToArray();}
static readonly string[][] heroLabels=IndexLabels(Heroes),mapLabels=IndexLabels(Maps),rankLabels=IndexLabels(Ranks);
static readonly string[] heroList=Heroes.Split('|').Select(s=>s.Split('=')[0]).ToArray(),mapList=Maps.Split('|').Select(s=>s.Split('=')[0]).ToArray();
static string FindName(string text,string lex){
 var t=Norm(text);if(lex==Heroes&&t=="美")return "美";if(t.Length<2)return "";
 var labels=lex==Heroes?heroLabels:lex==Maps?mapLabels:rankLabels;
 foreach(var item in labels)for(int j=1;j<item.Length;j++)if(t.Contains(item[j])){
  if(lex==Heroes&&item[j].Length<=3&&item[j][0]>='A'&&item[j][0]<='Z'&&t!=item[j]&&!Has(text.ToUpperInvariant(),"(?<![A-Z])"+item[j]+"(?![A-Z])"))continue;
  return item[0];}
 return "";}
const string Heroes="安娜=ANA|艾什=ASHE|巴蒂斯特=BAPTISTE|堡垒=BASTION|布里吉塔=BRIGITTE|卡西迪=卡西油=CASSIDY|D.Va=DVA|末日铁拳=DOOMFIST|回声=ECHO|源氏=GENJI|半藏=HANZO|伊拉锐=ILLARI|渣客女王=JUNKERQUEEN|狂鼠=JUNKRAT|朱诺=JUNO|雾子=KIRIKO|生命之梭=LIFEWEAVER|卢西奥=LUCIO|毛加=MAUGA|美=MEI=小美|天使=MERCY|莫伊拉=MOIRA|奥丽莎=ORISA|法老之鹰=PHARAH|拉玛刹=RAMATTRA|死神=REAPER|莱因哈特=REINHARDT|路霸=ROADHOG|西格玛=SIGMA|索杰恩=SOJOURN|士兵76=SOLDIER76|黑影=SOMBRA|秩序之光=SYMMETRA|托比昂=TORBJORN|猎空=TRACER|探奇=VENTURE|黑百合=WIDOWMAKER|温斯顿=WINSTON|破坏球=WRECKINGBALL|查莉娅=ZARYA|禅雅塔=ZENYATTA|骇灾=HAZARD|弗蕾娅=FREJA|无漾=WUYANG|斩仇=VENDETTA|安燃=ANRAN|多米娜=DOMINA|埃姆雷=EMRE|瑞稀=MIZUKI|飞天猫=JETPACKCAT|D.Mon=DMON|血律=DOCTRINE|哈德逊=哈德森=HUDSON|死怨=SHION|西拉=SIERRA";
const string Maps="拉克瓦广场|高架车站|渣客镇=JUNKERTOWN|暴雪世界=BLIZZARDWORLD|国王大道=KINGSROW|好莱坞=HOLLYWOOD|艾兴瓦尔德=EICHENWALDE|努巴尼=NUMBANI|中城=MIDTOWN|帕拉伊苏=PARAISO|多拉多=DORADO|里阿尔托=RIALTO|哈瓦那=HAVANA|直布罗陀=GIBRALTAR|66号公路=ROUTE66|皇家赛道=CIRCUITROYAL|香巴里寺院=SHAMBALI|釜山=BUSAN|伊利奥斯=ILIOS|漓江塔=LIJIANG|尼泊尔=NEPAL|绿洲城=OASIS|南极半岛=ANTARCTIC|萨摩亚=SAMOA|斗兽场=COLOSSEO|新皇后街=NEWQUEENSTREET|埃斯佩兰萨=ESPERANCA|鲁纳塞彼=RUNASAPI|新渣客城=NEWJUNKCITY|苏拉瓦萨=SURAVASA|花冈=HANAOKA|阿努比斯王座=THRONEOFANUBIS|阿特利斯=AATLIS=ATLIS|花村=HANAMURA|沃斯卡娅=VOLSKAYA|阿努比斯神殿=TEMPLEOFANUBIS|地平线=HORIZON|巴黎=PARIS|霓虹枢纽=NEONJUNCTION|监测站：格里姆火山=格里姆火山=GRIMSVOTN";
const string Ranks="青铜=BRONZE|白银=SILVER|黄金=GOLD|白金=铂金=PLATINUM=PIATINUM=PLRTINUM|钻石=DIAMOND|宗师=GRANDMASTER|大师=MASTER|冠军=CHAMPION";
static async Task<string> ReadRank(Bitmap b){
 string label=await TextAt(b,510,782,385,48,3,2);
 if(!System.Text.RegularExpressions.Regex.IsMatch(Norm(label),"RANKPROGRESS|段位进度|级别进度|竞技进度|等级进度|排名进度|段位進度"))return "";
 var prog=System.Text.RegularExpressions.Regex.Match(label.Replace(" ",""),@"(100|[0-9]{1,2})[%％]");
 var tier=Norm(await TextAt(b,760,660,425,78,0,1));string name=FindName(tier,Ranks);
 if(name=="")name=FindName(await TextAt(b,760,660,425,78,3,1),Ranks);
 var n=System.Text.RegularExpressions.Regex.Match(tier,"[1-5]$");
 var delta=System.Text.RegularExpressions.Regex.Match((await TextAt(b,481,834,956,45,3,2)).Replace(" ",""),@"[+＋−-][0-9]{1,3}[%％]");
 if(!delta.Success)delta=System.Text.RegularExpressions.Regex.Match((await TextAt(b,598,837,132,39,3,3)).Replace(" ",""),@"[+＋−-][0-9]{1,3}[%％]");
 string text=(name+(name!=""?n.Value:"")+" "+prog.Value+" "+delta.Value).Replace("％","%").Trim();
 return text;}
static bool RankLayout(Bitmap b){
 int[] rgb=Patch(b,960,936,226,77,60,16,5,6);
 int orange=0;for(int i=300;i<360;i++){var p=rgb[i];int g=(p>>8)&255;if(((p>>16)&255)>187&&g>55&&g<185&&(p&255)<78)orange++;}
 return orange>24;}

static async Task<bool> Elimination(Bitmap b){
 string text=Norm(await TextAt(b,621,575,678,181,3,1));
 return System.Text.RegularExpressions.Regex.IsMatch(text,"消灭了|消滅了|击杀了|ELIMINATED|连杀|KILLSTREAK");}
static async Task<string[]> Names(Bitmap b){
 var map=FindName(await TextAt(b,120,22,1050,43,3,1),Maps);
 var hero=FindName(await TextAt(b,1170,348,415,65,1,1),Heroes);
 if(hero=="")hero=FindName(await TextAt(b,1170,348,415,65,3,2),Heroes);
 if(hero==""){
 using(var c=Crop(b,1176,164,167,155,10,10)){
 int diff=0;var refPic=Convert.FromBase64String(mercy);
 for(int y=0;y<10;y++)for(int x=0;x<10;x++){var p=c.GetPixel(x,y);diff+=Math.Abs(p.R-refPic[3*(10*y+x)])+Math.Abs(p.G-refPic[3*(10*y+x)+1])+Math.Abs(p.B-refPic[3*(10*y+x)+2]);}
 if(diff<5400)hero="天使";}}
 return new[]{hero,map};}
const string mercy="P0dbYFpVSkxcvquTzMCfzMCf//3f/Pv7P0dbP0dbmYl3ybyY1cuu7uvb7OXQS0A3pI9fyLuXRUpbP0dbP0db9PDo7+rb49vG1syuybmWV0kvVTcfyLuXP0dbP0db+fTr4tvErqB/886z7Miy7ubSclo5rqKEP0dbVlFZ29O60sio3KyN/OHKppWFoHVhgnJMempGtaqHP0dbycCn0MeoTkE8+NzGCw8Q1aSMz8WlxGA6P0dbP0dbsJN8q6GE+d3H/OHK+9/I3q6T0semjkgwP0dbP0db9e/ep56B57ib/OHK+tzF2J5/Ni8oP0dbP0dbP0dbhGxiP0dbR0pb1JRv7MKnKR4aPzclP0dbP0dbP0dbz7amP0dbP0db7cSpJygo4cJ71dXQ29fMP0db";
static readonly string root=Application.StartupPath;
static readonly System.Text.Encoding utf=new System.Text.UTF8Encoding(false);
static string Json(object obj){return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(obj);}
static void Write(string path,string s){Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,s,utf);}

// Windows process loopback. The endpoint is scoped to the selected process tree.
[ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivation{void GetActivateResult(out int status,[MarshalAs(UnmanagedType.IUnknown)]out object result);}
[ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IReady{void ActivateCompleted(IActivation operation);}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudio{
 void Initialize(int mode,uint flags,long duration,long period,IntPtr format,IntPtr session);
 void BufferSize();void Latency();void Padding();void Supported();void Mix();void Period();
 void Start();void Stop();void Reset();void SetEventHandle(IntPtr e);
 void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IInput{
 void GetBuffer(out IntPtr p,out int frames,out int flags,IntPtr dev,IntPtr clock);
 void ReleaseBuffer(int frames);void GetNextPacketSize(out int size);
}
[StructLayout(LayoutKind.Explicit,Size=24)]
struct ParamsBlob{[FieldOffset(0)]public short type;[FieldOffset(8)]public int len;[FieldOffset(8)]public IntPtr ptr;[FieldOffset(16)]public IntPtr data;}
[DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
static extern int ActivateAudioInterfaceAsync(string device,ref Guid iid,ref ParamsBlob args,IReady handler,out IActivation op);
[ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAgile{}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]

[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]class MMEnum{}
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Endpoints{
 void List(int flow,int mask,out Devices devices);
 void Default(int flow,int role,out Device device);
 void Find([MarshalAs(UnmanagedType.LPWStr)] string id,out Device device);
}
[ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Devices{void Count(out int n);void Item(int index,out Device d);}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Device{
 void Activate(ref Guid iid,int context,IntPtr p,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
 void Properties(int access,out Props props);
 void Id([MarshalAs(UnmanagedType.LPWStr)]out string id);
}
[StructLayout(LayoutKind.Sequential)]struct Property{public Guid fmt;public int id;}
[ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface Props{void Count();void At();void Value(ref Property key,out ParamsBlob pv);}
[DllImport("ole32.dll")]static extern int PropVariantClear(ref ParamsBlob p);
static Dictionary<string,string> DeviceNames(int flow){
 var map=new Dictionary<string,string>();
 var e=(Endpoints)new MMEnum();Devices devices;e.List(flow,1,out devices);
 int count;devices.Count(out count);
 for(int i=0;i<count;i++)try{
 Device d;devices.Item(i,out d);string id;d.Id(out id);Props props;d.Properties(0,out props);
 var key=new Property{fmt=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),id=14};
 ParamsBlob v;props.Value(ref key,out v);
 try{if(v.type==31)map[id]=Marshal.PtrToStringUni(v.ptr);}finally{PropVariantClear(ref v);}
 }catch{}return map;
}
static IAudio Endpoint(string id,bool mic){
 var e=(Endpoints)new MMEnum();Device d;if(id=="")e.Default(mic?1:0,1,out d);else e.Find(id,out d);
 object obj;var iid=typeof(IAudio).GUID;d.Activate(ref iid,23,IntPtr.Zero,out obj);return (IAudio)obj;
}
static int Meter(string id,int volume){
 var client=Endpoint(id,true);var p=Marshal.AllocHGlobal(32);
 try{
 Marshal.Copy(new short[]{1,2,unchecked((short)48000),0,unchecked((short)192000),2,4,16,0},0,p,9);
 client.Initialize(0,0x80000000,2000000,0,p,IntPtr.Zero);
 var iid=typeof(IInput).GUID;object svc;client.GetService(ref iid,out svc);var input=(IInput)svc;
 int peak=0;short[] data=new short[65536];client.Start();
 try{for(int i=0;i<80;i++){System.Threading.Thread.Sleep(25);int n;input.GetNextPacketSize(out n);
 if(n==0)continue;int flags;IntPtr buf;input.GetBuffer(out buf,out n,out flags,IntPtr.Zero,IntPtr.Zero);
 try{if((flags&2)==0){Marshal.Copy(buf,data,0,n*2);for(int k=0;k<n*2;k++)peak=Math.Max(peak,Math.Abs((int)data[k]));}}finally{input.ReleaseBuffer(n);}
 }}finally{client.Stop();}return Math.Min(100,peak*volume/32768);
 }finally{Marshal.FreeHGlobal(p);Marshal.ReleaseComObject(client);}
}

public class AudioPipe:IReady,IAgile,IDisposable{
 readonly System.Threading.ManualResetEvent ready=new System.Threading.ManualResetEvent(false);
 readonly System.Threading.AutoResetEvent audioEvent=new System.Threading.AutoResetEvent(false);
 IAudio client;IInput input;Exception failure;volatile bool done;
 public readonly string name="wl-"+Guid.NewGuid().ToString("N");
 System.IO.Pipes.NamedPipeServerStream pipe;
 public void ActivateCompleted(IActivation operation){
  try{int status;object src;operation.GetActivateResult(out status,out src);Marshal.ThrowExceptionForHR(status);client=(IAudio)src;}
  catch(Exception ex){failure=ex;}finally{ready.Set();}}
 public void Open(int pid,string endpoint=null,bool microphone=false){if(microphone&&endpoint==null)throw new ArgumentNullException("endpoint");
  var iid=typeof(IAudio).GUID;IActivation activation;
  var p=Marshal.AllocHGlobal(32);
  try{
if(endpoint==null){   Marshal.Copy(new[]{1,pid,0},0,p,3);
   var param=new ParamsBlob{type=65,len=12,data=p};
   Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,ref param,this,out activation));
   if(!ready.WaitOne(2200))throw new TimeoutException("音频初始化超时");
   if(failure!=null)throw failure;}else client=Endpoint(endpoint,microphone);
   Marshal.Copy(new short[]{1,2,unchecked((short)48000),0,unchecked((short)192000),2,4,16,0},0,p,9);
   client.Initialize(0,microphone?0x80040000u:0x80060000u,10000000,0,p,IntPtr.Zero);
   iid=typeof(IInput).GUID;object service;client.GetService(ref iid,out service);input=(IInput)service;
   client.SetEventHandle(audioEvent.SafeWaitHandle.DangerousGetHandle());
   pipe=new System.IO.Pipes.NamedPipeServerStream(name,System.IO.Pipes.PipeDirection.Out,1,System.IO.Pipes.PipeTransmissionMode.Byte,System.IO.Pipes.PipeOptions.Asynchronous,0,196608);
   Task.Factory.StartNew(Pump,TaskCreationOptions.LongRunning);
  }finally{Marshal.FreeHGlobal(p);}
 }

 // Drain WASAPI even while the encoder is blocked on a video or a second audio stream.
 sealed class PcmQueue {
  readonly byte[] ring=new byte[192000*3];
  int read,count;
  public int dropped;
  public void Feed(IntPtr src,int length,bool silence){
   lock(ring){
    if(length>ring.Length)return;
    int skip=Math.Max(0,count+length-ring.Length);
    read=(read+skip)%ring.Length;count-=skip;dropped+=skip;
    int tail=(read+count)%ring.Length,n=Math.Min(length,ring.Length-tail);
    if(silence){Array.Clear(ring,tail,n);Array.Clear(ring,0,length-n);}
    else{Marshal.Copy(src,ring,tail,n);if(length>n)Marshal.Copy(IntPtr.Add(src,n),ring,0,length-n);}
    count+=length;System.Threading.Monitor.Pulse(ring);
   }}
  public int Pull(byte[] dest,int cap){
   lock(ring){
    if(count==0)System.Threading.Monitor.Wait(ring,15);
    int len=Math.Min(cap,count),n=Math.Min(len,ring.Length-read);
    System.Buffer.BlockCopy(ring,read,dest,0,n);if(len>n)System.Buffer.BlockCopy(ring,0,dest,n,len-n);
    read=(read+len)%ring.Length;count-=len;return len;
   }}
 }
 readonly PcmQueue pcm=new PcmQueue();
 long padded;
 public string Report(){return "补静音 "+(padded/192)+" ms，缓冲溢出 "+(pcm.dropped/192)+" ms"+(failure==null?"":"，"+failure.Message);}
 void Collect(){
  try{
   while(!done){
    audioEvent.WaitOne(10);
    while(!done){
     int n;input.GetNextPacketSize(out n);if(n<=0)break;
     IntPtr data;int flags;input.GetBuffer(out data,out n,out flags,IntPtr.Zero,IntPtr.Zero);
     try{pcm.Feed(data,n*4,(flags&2)!=0);}finally{input.ReleaseBuffer(n);}
    }
   }
  }catch(Exception ex){if(!done)failure=ex;}
  finally{try{client.Stop();}catch{}audioEvent.Dispose();}
 }
 public DateTime epoch;
 void Pump(){
  try{
   if(done)return;
   client.Start();int initial=(int)Math.Min(3000,Math.Max(0,(DateTime.UtcNow-epoch).TotalMilliseconds));var clock=System.Diagnostics.Stopwatch.StartNew();
   var producer=new System.Threading.Thread(Collect){IsBackground=true,Name="WatchLog WASAPI",Priority=System.Threading.ThreadPriority.AboveNormal};
   producer.Start();pipe.WaitForConnection();if(done)return;
   var w=new BinaryWriter(pipe);w.Write(0x46464952);w.Write(-1);w.Write(0x45564157);w.Write(0x20746d66);w.Write(16);
   w.Write(0x20001);w.Write(48000);w.Write(192000);w.Write(0x100004);w.Write(0x61746164);w.Write(-1);
   var buf=new byte[7680];long sent=0;for(int remain=initial*192;remain>0;remain-=buf.Length)pipe.Write(buf,0,Math.Min(remain,buf.Length));
   while(!done){
    int n=pcm.Pull(buf,buf.Length);
    if(n==0){
     long late=clock.ElapsedMilliseconds*192-sent;
     if(late<192*180)continue;
     n=(int)Math.Min(buf.Length,late-192*140);Array.Clear(buf,0,n);padded+=n;
    }
    pipe.Write(buf,0,n);sent+=n;
   }
  }catch(Exception ex){if(!done)failure=ex;}
  finally{done=true;try{pipe.Dispose();}catch{}}
 }


 public void Dispose(){done=true;if(pipe!=null)pipe.Dispose();}
}



class Movie{

class LabelPoint{public double at;public string hero,map,queue,rule;}
readonly List<LabelPoint> points=new List<LabelPoint>();
public void Snapshot(string hero,string map,string queue,string rule){
 var p=points.LastOrDefault();
 if(p!=null&&p.hero==hero&&p.map==map&&p.queue==queue&&p.rule==rule)return;
 points.Add(new LabelPoint{at=Math.Max(0,(DateTime.Now-zero).TotalSeconds),hero=hero,map=map,queue=queue,rule=rule});
}
void ClipLabel(string f,double start,double end){
 var times=events.Where(e=>e.Item1>=start&&e.Item1<=end).ToList();
 double at=times.Count==0?(start+end)/2:times[times.Count/2].Item1;
 var p=points.LastOrDefault(x=>x.at<=at+0.6);
 if(p!=null)Write(f+".labels.json",Json(new{hero=p.hero,map=points.Where(x=>x.map!="").Select(x=>x.map).FirstOrDefault()??"",queue=p.queue,rule=p.rule}));
}


 string audioReport="";
 public string folder;
 public DateTime zero;
 public System.Diagnostics.Process process;
 public System.Collections.Generic.List<Tuple<double,string>> events=new System.Collections.Generic.List<Tuple<double,string>>();
 public void Mark(string what){events.Add(Tuple.Create(Math.Max(0,(DateTime.Now-zero).TotalSeconds),what));}

 AudioPipe sound;
 public string encoder="",silentReason="",meta="";
 volatile bool gotFrame;
 string issue="";
 void StopEncoder(){
  try{
   if(process!=null&&!process.HasExited){
    try{process.StandardInput.Write("q");process.StandardInput.Flush();}catch{}
    if(!process.WaitForExit(5000)){process.Kill();process.WaitForExit(2000);}
   }
  }finally{audioReport=(sound==null?"":"游戏/设备 "+sound.Report())+(mic==null?"":" 麦克风 "+mic.Report());if(sound!=null)sound.Dispose();sound=null;if(mic!=null)mic.Dispose();mic=null;}
 }
 public void Begin(int pid,IntPtr hwnd){
  folder=Path.Combine(videos,DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
  Directory.CreateDirectory(folder);
foreach(var codec in new[]{cfg.codec+"_nvenc",cfg.codec+"_amf",cfg.codec+"_qsv"}){prefix="cache_"+codec+"_";
   int owner;GetWindowThreadProcessId(hwnd,out owner);
   if(owner!=pid||owner==0)throw new Exception("游戏窗口已关闭");
   string target=Path.Combine(folder,DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss")+"_"+codec+".mp4");original=target;
   string args="-hide_banner -loglevel error -nostats -stats_period 0.3 -progress pipe:1 -n ";
args+=Mix(pid);
    string origin=((captureEpoch-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds).ToString("F6",System.Globalization.CultureInfo.InvariantCulture);





   args+="-filter_complex gfxcapture=hwnd="+hwnd.ToInt64()+":capture_cursor=0:display_border=0:max_framerate="+cfg.fps+
    ":resize_mode=scale_aspect:width="+(cfg.height*16/9)+":height="+cfg.height+",setpts=(time(0)-"+origin+")/TB,fps=fps="+cfg.fps+":start_time=0 -bf 0 -c:v "+codec+(codec.EndsWith("_nvenc")?" -preset p3 -tune ll":"")+
 " -fps_mode cfr -r "+cfg.fps+" -b:v "+cfg.mbps+"M -g "+(cfg.fps*2)+(Rolling?" -force_key_frames expr:gte(t,n_forced*4) -f segment -segment_time 4 -reset_timestamps 1 "+Quote(Path.Combine(folder,prefix+"%06d.mkv")):" -movflags +frag_keyframe+empty_moov+default_base_moof "+Quote(target));
   var info=new System.Diagnostics.ProcessStartInfo(ffmpeg,args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true};
   gotFrame=false;
   process=new System.Diagnostics.Process{StartInfo=info};
   process.OutputDataReceived+=(s,e)=>{int value;if(s==process&&e.Data!=null&&e.Data.StartsWith("frame=")&&int.TryParse(e.Data.Substring(6),out value)&&value>0)gotFrame=true;};
   process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)issue=e.Data;};
   try{
    process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();
    
    for(int i=0;i<100&&!process.HasExited;i++){
     if(gotFrame){zero=captureEpoch.ToLocalTime();encoder=codec.ToUpperInvariant();return;}
     System.Threading.Thread.Sleep(60);}
   }finally{if(zero==DateTime.MinValue)StopEncoder();}
   if(File.Exists(target)&&new FileInfo(target).Length<16384)File.Delete(target);
   if(!process.HasExited)break;
  }
  throw new Exception("无法采集游戏窗口或启动显卡编码。"+issue);
 }

 readonly Options cfg=opt;
 AudioPipe mic;
 string original="",prefix="";
 public bool Rolling{get{return cfg.only&&cfg.clips;}}
 public bool Clips{get{return cfg.clips;}}
 public bool NeedsTail(DateTime now){double t=(now-zero).TotalSeconds;return events.Any(e=>e.Item1+Policy(cfg,e.Item2).post>t);}
 DateTime captureEpoch;
 string Mix(int pid){captureEpoch=DateTime.UtcNow;
 string a="",filter="";int n=0;silentReason="";
 if(cfg.audio)try{
 sound=new AudioPipe{epoch=captureEpoch};sound.Open(pid,cfg.system?cfg.output:null,false);a+=Input(sound);n++;
 }catch{if(sound!=null)sound.Dispose();sound=null;silentReason=" · 播放声音不可用";}
 if(cfg.mic)try{
 mic=new AudioPipe{epoch=captureEpoch};mic.Open(pid,cfg.input,true);a+=Input(mic);
 filter="["+n+":a]volume="+cfg.gain+"/100[m];"+(n==1?"[0:a][m]amix=inputs=2:normalize=0:duration=longest[a]":"[m]anull[a]");n++;
 }catch{if(mic!=null)mic.Dispose();mic=null;silentReason+=" · 麦克风不可用";}
 return a+(n==0?"":(filter==""?" -map 0:a ":" -filter_complex "+Quote(filter)+" -map [a] ")+" -c:a aac -b:a 160k ");
 }
 static string Input(AudioPipe pipe){return @" -f wav -ignore_length 1 -probesize 32 -analyzeduration 1 -i \\.\pipe\"+pipe.name+" ";}
 static IEnumerable<Tuple<double,double>> Ranges(IEnumerable<Tuple<double,string>> list,Options cfg){
 var spans=list.Select(e=>{var r=Policy(cfg,e.Item2);return Tuple.Create(Math.Max(0,e.Item1-r.pre),e.Item1+r.post);}).OrderBy(e=>e.Item1);
 double l=-1,rgt=0;
 foreach(var span in spans){
 if(l>=0&&span.Item1>rgt){yield return Tuple.Create(l,rgt);l=-1;}
 if(l<0)l=span.Item1;rgt=Math.Max(rgt,span.Item2);}
 if(l>=0)yield return Tuple.Create(l,rgt);
 }
 static int Part(string f){return int.Parse(Path.GetFileNameWithoutExtension(f).Split('_').Last());}
 string[] Parts(){return Directory.GetFiles(folder,prefix+"*.mkv").OrderBy(f=>f).ToArray();}
 static bool Hits(int i,Tuple<double,double> range){return i*4<range.Item2+0.15&&(i+1)*4>range.Item1;}
 public void Sweep(){
 if(!Rolling||sweeping)return;
 sweeping=true;var saved=Ranges(events.ToArray(),cfg).ToArray();
 Task.Run(()=>{try{
 var parts=Parts();if(parts.Length<26)return;
 int edge=Part(parts.Last())-24;
 foreach(string f in parts){int i=Part(f);if(i<edge&&!saved.Any(s=>Hits(i,s)))File.Delete(f);}
 }catch{}finally{sweeping=false;}});
 }
 volatile bool sweeping;
 // Keep raw candidate ranges for rolling retention. Rank only at export.
 static IEnumerable<Tuple<double,double>> SelectRanges(List<Tuple<double,string>> list,Options cfg,double duration){
 if(!cfg.only||!cfg.curated)return Ranges(list,cfg);
 var keep=list.Where(e=>e.Item2=="手动标记").ToList();
 var ranked=list.Where(e=>e.Item2!="手动标记").Select(e=>new{
 item=e,score=(e.Item2=="最佳镜头"?11:e.Item2=="团灭"?10:e.Item2=="四杀及以上"?9:e.Item2=="三杀"?8:e.Item2=="双杀"?7:e.Item2=="消灭"?1:5)*10+
 Math.Min(9,list.Count(q=>q.Item2=="消灭"&&Math.Abs(e.Item1-q.Item1)<6))
 }).OrderByDescending(e=>e.score).ThenBy(e=>e.item.Item1);
 int budget=Math.Max(1,(int)Math.Ceiling(duration/100.0));
 var selected=new List<Tuple<double,double>>();
 foreach(var c in ranked){
 var e=c.item;var r=Policy(cfg,e.Item2);
 double t=e.Item1,left=Math.Max(0,t-Math.Min(12,r.pre)),right=t+Math.Min(6,r.post);
 if(selected.Any(a=>left<a.Item2+12&&right>a.Item1-12)||keep.Any(a=>Math.Abs(t-a.Item1)<20))continue;
 selected.Add(Tuple.Create(left,right));if(selected.Count>=budget)break;
 }
 var all=selected.Concat(Ranges(keep,cfg)).OrderBy(s=>s.Item1);
 var merged=new List<Tuple<double,double>>();
 foreach(var s in all){
 if(merged.Count==0||merged.Last().Item2<s.Item1)merged.Add(s);
 else merged[merged.Count-1]=Tuple.Create(merged.Last().Item1,Math.Max(s.Item2,merged.Last().Item2));
 }
 return merged;
 }

 void FinishRing(){
 int i=0;var parts=Parts();
 if(parts.Length==0)throw new Exception("未产生视频缓存");
 foreach(var range in SelectRanges(events,cfg,(Part(parts.Last())+1)*4)){
 var files=parts.Where(f=>Hits(Part(f),range)&&new FileInfo(f).Length>0).ToArray();
 if(files.Length==0)throw new Exception("高光缺少画面，已保留缓存");
 var manifest=Path.Combine(folder,"ring.txt");
 File.WriteAllLines(manifest,files.Select(f=>"file '"+Path.GetFileName(f)+"'"),utf);
 string dst=Path.Combine(folder,"高光_"+(++i).ToString("00")+".mp4");
 var ci=System.Globalization.CultureInfo.InvariantCulture;double offset=Math.Max(0,range.Item1-Part(files[0])*4);RunFF("-loglevel error -f concat -safe 1 -i "+Quote(manifest)+" -t "+(range.Item2-range.Item1+offset).ToString("F3",ci)+" -map 0 -c copy -bsf:v setts=pts=N/("+cfg.fps+"*TB):dts=N/("+cfg.fps+"*TB):duration=1/("+cfg.fps+"*TB) -bsf:a setts=pts=N*1024/(48000*TB):dts=N*1024/(48000*TB):duration=1024/(48000*TB) -movflags +faststart "+Quote(dst));
 if(new FileInfo(dst).Length<1024)throw new Exception("剪辑失败，已保留缓存");
 ClipLabel(dst,range.Item1,range.Item2);Write(dst+".managed","1");File.Delete(manifest);}
 foreach(string f in parts)if(File.Exists(f))File.Delete(f);
 }
 public void End(){
 StopEncoder();
 Write(Path.Combine(folder,"事件.json"),Json(events));Write(Path.Combine(folder,"识别时间线.json"),Json(points));Write(Path.Combine(folder,"录音诊断.txt"),audioReport);
 if(meta!="")Write(Path.Combine(folder,"对局.json"),meta);
 if(Rolling){FinishRing();return;}
 if(!File.Exists(original)||new FileInfo(original).Length<1024)throw new Exception("没有可用录像");
 Write(original+".managed","1");if(!cfg.clips)return;
 int n=0;
 foreach(var seg in Ranges(events,cfg)){
 string dst=Path.Combine(folder,"高光_"+(++n).ToString("00")+".mp4");
 var ci=System.Globalization.CultureInfo.InvariantCulture;
 RunFF("-loglevel error -ss "+seg.Item1.ToString("F2",ci)+" -i "+Quote(original)+" -t "+(seg.Item2-seg.Item1).ToString("F2",ci)+" -map 0 -c copy -movflags +faststart "+Quote(dst));
 ClipLabel(dst,seg.Item1,seg.Item2);Write(dst+".managed","1");}
 }
}
























class BoardLayout{public bool compactEnglish,centered;public int[] columns;public int lineY;
 public int x,y,row,variant; public string label="",place="",kind=""; public int edge,first,step;
 public double z;
 public Bitmap Slice(Bitmap b,int dx,int dy,int w,int h,int W,int H,bool precise=false){
 if(!precise&&W>=200&&H>=40){
  int left=(int)Math.Round(x+dx*z),top=(int)Math.Round(y+dy*z);
  int width=(int)Math.Round(w*z),height=(int)Math.Round(h*z);
  if(left>=0&&top>=0&&left+width<=b.Width&&top+height<=b.Height&&width>1&&height>1)
   return TextTile(b,left,top,width,height,W,H);
 }
 var dest=new Bitmap(W,H);
 var src=new RectangleF((float)(x+dx*z),(float)(y+dy*z),(float)(w*z),(float)(h*z));
 using(var g=Graphics.FromImage(dest)){
  // Crop only in-memory regions. Cloning a file-backed JPEG can trigger repeated full decodes.
  var roi=Rectangle.Ceiling(src);roi.Inflate(3,3);
  if(W<=480&&H<=128&&b.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.MemoryBmp.Guid&&
     roi.X>=0&&roi.Y>=0&&roi.Right<=b.Width&&roi.Bottom<=b.Height){
   using(var tile=b.Clone(roi,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
    src.Offset(-roi.X,-roi.Y);g.DrawImage(tile,new Rectangle(0,0,W,H),src,GraphicsUnit.Pixel);}
  }else g.DrawImage(b,new Rectangle(0,0,W,H),src,GraphicsUnit.Pixel);
 }return dest;}
}
static bool Header(Color c){return c.R>170&&Math.Abs(c.R-c.B)<30&&Math.Abs(c.R-c.G)<24;}
static BoardLayout FastLayout(Bitmap b){
 double unit=Math.Min(b.Width/1920.0,b.Height/1080.0);
 int cx=b.Width/2,cy=b.Height/2;
 foreach(int origin in new[]{370,318}){
  int x=cx+(int)Math.Round((origin-960)*unit),y=cy-(int)Math.Round(383*unit);
  double z=unit*16/15;
  int hits=0;
  for(int j=0;j<20;j++)if(Header(b.GetPixel(x+(int)((25+j*37)*z),y+(int)(6*z))))hits++;
  if(hits<15||!Header(b.GetPixel(x+(int)(752*z),y+(int)(10*z)))||Header(b.GetPixel(x+(int)(783*z),y+(int)(10*z))))continue;
  var levels=new int[5];
  for(int j=0;j<5;j++){
   int yy=y+(int)((46+j*62)*z),sum=0,n=0;
   for(int k=310;k<716;k+=12){
    var p=b.GetPixel(x+(int)(z*k),yy);
    if(p.B>p.R+20&&p.G>p.R+20){sum+=p.G+p.B;n++;}}
   if(n<16)break;levels[j]=sum/n;
  }
  if(levels.Min()>0&&levels.Max()-levels.OrderByDescending(v=>v).Skip(1).First()>18)return new BoardLayout{x=x,y=y,z=z,row=Array.IndexOf(levels,levels.Max())};
 }
 return null;
}

static byte[] MapInk(Bitmap b,int x,int y,int width){
 double u=Math.Min(b.Width/852.0,b.Height/480.0);
 int left=(int)Math.Round((b.Width-852*u)/2+(x-width)*u);
 int top=(int)Math.Round((b.Height-480*u)/2+(y-6)*u);
 var p=SampleRect(b,left,top,(int)Math.Round(width*u),(int)Math.Round(12*u),width,12,0,12,1);
 var v=new byte[width*12];
 for(int i=0;i<v.Length;i++){int c=p[i];int l=Math.Min((c>>16)&255,Math.Min(c&255,(c>>8)&255));v[i]=(byte)Math.Max(0,l-85);}
 return v;
}
static readonly Dictionary<string,byte[]> mapInk=new Dictionary<string,byte[]>{
 {"伊利奥斯",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAVAAoAAAASEQAAAAAAAAAKDhsREQAAACEWIR0SAAAAAAADAAAMAAMAAAAAAAAAAAAAAAAAAAkEAgAAAA0BAAAAAAAAAAcdAAAhDiUAAAAoFwAAAAAAAAAAHzUaBwAAAAwKBAACFggAAAYKAAAMAAYAAAAkDgAAAAAAAAAAABYAAAAAAAoNDgAAAgAAAAAAABIiDR8AAAAWGQAAAAAAAAAAABEAAAAAAA4GGRwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFzIaBgAAAAoIDyQAAAAAAAAAAAAAAAAAAAAAAAAAAAIAAAAAAAAAAQAAAAAAAAsAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"好莱坞",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUAAAwAAAAAAAAAAAYAAAAAABIaAAAAFQ4AAAAPGBoeCgAAABQAABAMGAAAAAAQDwgAAAAAAAAAAAcOBwIAAAArBwkAAA8AAAAAAAAFAAAOAAAAAgcJDAcbAAAAEQAAAAAMAAAAAAAAAwAOFwAAAAAHFBQQCQAAAAAAAAcIEAAAAAAAIQAAAAAAAAAAFjI0JwcAAAABAAAGBQgAAAAAAB4AAAAAAAAAAAAMBwAAAAAADwAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"国王大道",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAMNAwwLAA0AAAAAABgNAAAAAAAAAA0AAAAAAAAADSciGAMAAAAAAA4LAAAAAAAAAAAAAAAAAAAACicJAAAAAAAACyAVFwAAAAAAABQVAAAAAAAAABMAAAAAAAAAACMAAAAAAAcAFxICHgUAAAIAABIsCAUAAAAAABwLAAAAAAAAABgAAAAAAAAADwoAEwcAAAQAAAgdBg8AAAAAAAAAAAAAAAAABQACAAAAAAAAEA8AFQUAAAQNDQwFABkAAAAAAAgAAAAAAAAAAAAACAAAAAcLEhIHFwQAAAADAAAAAAUAAAAAAAAAAAAAAAAAAAAAAAAAAAECAwUGEQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"斗兽场",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABQYAAAAAAAAAAAAAAAAAAAARGBwfHAAAAAAAAAgfAAAAAAAAAAAAAAAAAAAPERQZDBwAAAAlDQANBAAAAAAAAAAAAAAAAAAAAQcOFgoYAAAAFQgeKBgKAAAAAAAAAAASAAAAAAAQERUYGwAAAAAAAAcTGwAAAAAAAAQGKBcAAAAEDhEWFhgAAAAAAAcFAAwAAAAAAAAAAAkAAAAAAAUJExQVAAAAFQoHEgAMAAAAAAAAAAAAAAAAAAAAAAQHCwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"花冈",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAAXEAIZBgAAAAYAAAAAAwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUdAAAAAAAAABIAAAsRAAAAAAAACh4AAAAAAAAAEAAAJAAAAAAAAAAAAAAMAAAAAAAAAAANAAABAAAJAAAAABYAAAAAAAAAAAADAQcAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"伊利奥斯 - 废墟",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADAAAAAAAAAsAAAAAAAAAAAAIAAAAAAAIAAYIAAAEAAAAAAAAAAAAAAAAAAACAAAAAAAAAAAACAAAAAAAAAAAAAAlBxMEAAAQIwAAAAAAAAAbGCEaExYAACQcKyElAAAAAAAAAAAAAAAAAAcMBxQGDgAAAA0AABMmHQAAAAAAAB0AACAACxEAAAElAAYAAAAAABIaIR4KEwAAFA8aBhcAAAAAAAAAAAAAAAAAAAUCCQAHAAACGREaKhwVAwABAAAAKwAAKgkYFQAAHzcEDAAAAAAAEx4uJxIcAAASGCIEEhMYAAAAAAAAAAAAAAAACSIfDBEAAAAAAAEbGBUAAAEAAAAZAAAdAAwIAAAWLgAAAAAAAAALAAwAABMAABMYJREDAAAAAAAAAAAAAAAAAAAAJhQECAAAAAAAAAARFAAAAgAAAAoAACYADgAAAAYUAwUAAAAAAQcAIwoABQAAIRsgJAwAAAAAAAAAAAAAAAAAAAAbEgsRAAAACBIKAw4UAAAAAAAADwAAAAAAAAAAAAUAAAAAAAAAABgwJwoAAAAoFRcsAAAEAAAAAAAAAAAAAAASAAAPGQgAAAAGHhwZExwAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAcAABEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABwwLEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"拉克瓦广场",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAiAAAGEgAAAAAVFDQeEAwAAAAaEwYAAAAAAAYAABADAAAAAAcAAAAZBwAAAAAhAAAAAAMAAAAMCyMTCgAAAAAJCAAAAAAAAAsAAAAAAAAAACIAAAoAAAAAAAAUAAAAAAAAAAAcAgUADwoAAAAPGQMNCQAAAAIAAAAAAAAAAAcACy0RCQAAAAAtAAAAAAMAAAAcAAAADAYAAAALAAAAAgAAAAMAAAAAAAAAAAAAAAgODQEAAAAXAAAAAAAAAAASKgQdEwAAAAAIAAUEAAAAAAkAAAAAAAAAAAAAAAAAAAAAAAAHAAAAAAMAAAAHCQAIAAgAAAANAAAAAAkAAAYAAAAAAAAAAA4GAAAAAAAAAAAHAAAABAQAAAQOAAAACR8AAAADAAAAABcAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
{"高架车站",Convert.FromBase64String("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHABENAQAAAAARAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAZHyAnHgIAAAATCw0SABYAAAAaGgQAAAAAABAYAAAABAAAAAAJHQgTGgAAAAAAABYWABAAAAAJAAAAAAAAAAAAAwAAAAAAAAARHwoMGg0AAAAHCxIODA8AAAAFABAGAAAAAAAAAAAPAAAAAAAXGhgYEhAAAAADEhwKAgAAAAAAABYIAQAAAAcPChYLCQoAAAAFDRcZCAAAAAAMIzQtDAAAAAAAABUAAAAAAAANBA0AAAkAAAAABxQaGAsAAAABDR8QAAAAAAAACBwAAAAAAAANGCAACxwAAAAAAAAFEg8AAAAAAAAAAAAAAAAAAAAAAAAAAAAACAwHCgUAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")},
};
// Sparse dot products use only non-black reference pixels. Integral sums supply the window energy.
sealed class InkRef{
 public readonly int width,energy;
 public readonly int[] offsets,values;
 public InkRef(byte[] data){
  width=data.Length/12;var pos=new List<int>();var weights=new List<int>();
  for(int y=1;y<11;y++)for(int x=0;x<width;x++){
   int a=data[y*width+x];if(a==0)continue;
   energy+=a*a;pos.Add(y*90+x);weights.Add(a);
  }
  offsets=pos.ToArray();values=weights.ToArray();
 }
}
static class InkIndex{
 public static readonly Dictionary<string,InkRef> All=mapInk.ToDictionary(k=>k.Key,k=>new InkRef(k.Value));
}
[ThreadStatic]static int[] inkIntegral;
[ThreadStatic]static byte[] inkWindow;
static string ReadMapHeader(Bitmap b,int type){
 if(mapInk.Count==0)return "";
 int right=type==6?770:755,cy=type==6?19:25;
 double win=0;string result="";
 foreach(int pos in type==6?new[]{0,1}:type==3?new[]{0,1}:new[]{0,1,2}){
 var scan=MapInk(b,right+3-(pos==1?8:0),cy+(pos==2?6:0),90);
 double best=0,second=0;string place="";
 var integral=inkIntegral??(inkIntegral=new int[91*17]);
 var padded=inkWindow??(inkWindow=new byte[90*16]);
 Array.Copy(scan,0,padded,180,1080);
 for(int y=0;y<16;y++){
  int sum=0;
  for(int x=0;x<90;x++){
   int v=padded[y*90+x];sum+=v*v;
   integral[(y+1)*91+x+1]=integral[y*91+x+1]+sum;
  }
 }
 foreach(var pair in InkIndex.All){
 var reference=pair.Value;int w=reference.width;
 double peak=0;
 for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++){
  int x=87-w+dx,t=(dy+3)*91+x,bottom=t+910;
  int bb=integral[bottom+w]-integral[bottom]-integral[t+w]+integral[t];
  if(bb==0||reference.energy==0)continue;
  int dot=0,start=(dy+2)*90+x;
  for(int k=0;k<reference.offsets.Length;k++)dot+=reference.values[k]*padded[start+reference.offsets[k]];
  peak=Math.Max(peak,dot/Math.Sqrt((double)reference.energy*bb));
 }
 if(peak>best){second=best;best=peak;place=pair.Key;}else if(peak>second)second=peak;
 }
 if(best>.65&&best-second>.09&&best>win){win=best;result=place;}
 if(win>.82)break;
 }
 return result.StartsWith("伊利奥斯")?"伊利奥斯":result;
}
static bool RankBadges(Bitmap b){
 var p=Patch(b,1510,76,380,70,190,35);
 int text=0,bar=0,first=0,second=0;
 for(int y=3;y<31;y++)for(int x=0;x<190;x++){
 int c=p[y*190+x],r=(c>>16)&255,g=(c>>8)&255,blue=c&255;
 if(x<100&&y<24&&r>160&&g>160&&blue>160)text++;
 if(x>=138&&x<151&&y>=14&&y<24&&r>160&&g>160&&blue>160)bar++;
 if(g>100&&blue>110&&Math.Max(g,blue)-r>22){if(x>100&&x<137)first++;if(x>=151)second++;}
 }
 return text>55&&bar>3&&first>32&&second>32;
}
static bool Pale(Color c){return c.R>145&&Math.Abs(c.R-c.B)<45&&Math.Abs(c.R-c.G)<35;}
static BoardLayout Panel(Bitmap b,bool readPlace=true){
 double u=Math.Min(b.Width/852.0,b.Height/480.0);
 int dx=(int)Math.Round((b.Width-852*u)/2),dy=(int)Math.Round((b.Height-480*u)/2);
 int center=dx+(int)(300*u);
 foreach(int line in new[]{80,85,76,89}){
 int yy=dy+(int)(line*u);
 if(!Pale(b.GetPixel(center,yy))||!Pale(b.GetPixel(dx+(int)(201*u),yy))||!Pale(b.GetPixel(dx+(int)(456*u),yy)))continue;
 int a=center,r=center,hits=0;
 for(int x=65;x<590;x+=2){
  int px=dx+(int)(x*u);
  if(!Pale(b.GetPixel(px,yy)))continue;
  if(x<300&&x>170||x>=300&&x<460)hits++;
  if(x<190&&Pale(b.GetPixel(px+(int)(5*u),yy)))a=Math.Min(a,px);
  if(x>450&&Pale(b.GetPixel(px-(int)(5*u),yy)))r=Math.Max(r,px);
 }
 if(hits<105)continue;
 int top=yy;while(top>0&&yy-top<22*u&&Pale(b.GetPixel(dx+(int)(202*u),top-1)))top--;
 if((top-dy)/u<66)continue;
 double width=(r-a)/u;
 if(width<290||width>506||Math.Abs((a+r-2*dx)/u-646)>15)continue;
 int type=width>460?3:width<360?6:5;
 if((top-dy)/u>81||type==6&&(top-dy)/u>74)continue;
 if(type==5&&(top-dy)/u<71&&width<390)continue;
 int allied=0,enemy=0,gap=0;
 for(int x=215;x<=435;x+=10){
  int px=dx+(int)(x*u);
  var c=b.GetPixel(px,dy+(int)(145*u));var d=b.GetPixel(px,dy+(int)(318*u));var g=b.GetPixel(px,dy+(int)(246*u));
  if(c.B>c.R+20||c.R>c.G+24||c.G>c.R+22)allied++;
  if(d.R>d.G+28||d.B>d.R+24)enemy++;
  if(g.R+g.G+g.B<340)gap++;}
 if(allied<12||enemy<11||gap<12)continue;
 double z=u*76/160;
 var l=new BoardLayout{x=r+(int)Math.Round(14*u-798*z),y=dy+(int)Math.Round((type==3?74:69)*u),z=z,row=-1,variant=type};
 l.edge=r;
 l.step=(int)Math.Round((type==6?24.9:type==3?27.5:(232-(top-dy)/u-15)/5)*u);
 l.first=top+(int)Math.Round((type==6?12:15)*u)+l.step/2;
 int rows=type==6?6:5;var brightness=new int[rows];int[] samples=new int[38];
 for(int j=0;j<rows;j++){
  int y=l.first+l.step*j;
  for(int k=0;k<38;k++){
   var p=b.GetPixel(r-(int)Math.Round((22+k*(type==6?4.65:5.7))*u),y);
   samples[k]=p.R+p.G+p.B;
  }
  Array.Sort(samples);brightness[j]=samples[18];
 }
 int winner=Array.IndexOf(brightness,brightness.Max());
 Array.Sort(brightness);
 if(brightness[rows-1]-brightness[rows-2]>55)l.row=winner;
 if(readPlace)l.place=ReadMapHeader(b,type);
 if(type==3)l.kind="角斗领域";
 else if(HasBanStrip(b)||RankBadges(b))l.kind="竞技";
 return l;
 }return null;
}
static int Gray27(int p){return Math.Min(p&255,Math.Min((p>>8)&255,(p>>16)&255));}
// English compact table. Use the unique missing endorsement button to avoid
// treating a hovered ally as the local player.
static BoardLayout CompactEnglish(Bitmap b,int[] p,int start,int end,int offset,double u,bool readPlace){
 int W=600,a=-1,z=-1;var cols=new List<int>();
 for(int x=0;x<W;x++){
  int dark=0;
  for(int y=start+5;y<=end-5;y++)if(Gray27(p[y*W+x])<121)dark++;
  if(dark>=2){if(a<0)a=x;z=x;}
  else if(a>=0&&x-z>=6){int width=z-a+1;if(width>=4&&width<=40)cols.Add(offset+(a+z+1)/2);a=-1;}
 }
 if(cols.Count>6&&cols[6]-cols[5]>110)cols.RemoveRange(6,cols.Count-6);
 if(cols.Count!=6||cols[0]<660||cols[0]>880)return null;
 for(int j=1;j<6;j++)if(Math.Abs(cols[j]-cols[j-1]-(j<3?43:j==3?69:78))>4)return null;
 int top=149+end,pitch=56,right=cols[5]+73;
 int owner=-1,regular=0;
 for(int j=0;j<6;j++){
  var slot=Patch(b,right-28,top+j*pitch+14,24,25,8,8);
  int light=0;for(int k=0;k<64;k++)if((slot[k]&255)>46||((slot[k]>>16)&255)>46)light++;
  if(light>=36)regular++;
  else if(light<6){if(owner>=0)return null;owner=j;}
 }
 if(regular!=5||owner<0)return null;
 int y0=top+owner*pitch+28;
 var color=Patch(b,cols[0]-18,y0-19,330,10,32,2);
 int blue=0;for(int k=0;k<64;k++){int c=color[k];if((c&255)-(c>>16&255)>65||((c>>16)&255)-(c&255)>65)blue++;}
 if(blue<40)return null;
 int edge=b.Width/2+(int)Math.Round((right-960)*u);
 var l=new BoardLayout{compactEnglish=true,row=owner,columns=cols.ToArray(),lineY=y0,variant=6,edge=edge,first=b.Height/2+(int)Math.Round((top+28-540)*u),step=(int)Math.Round(pitch*u),z=u*16/15};
 l.x=edge-(int)(770*u);l.y=b.Height/2-(int)(383*u);
 if(readPlace)l.place=ReadMapHeader(b,6);
 if(HasBanStrip(b)||RankBadges(b))l.kind="竞技";
 return l;
}

static BoardLayout HeaderLayout(Bitmap b,bool readPlace=true){
 // Cheap check before sampling the white table header.
 double u=Math.Min(b.Width/1920.0,b.Height/1080.0);
 if(u<0.78)return null;
 int cy=b.Height/2,cx=b.Width/2,yes=0;
 foreach(int sy in new[]{174,184,193})if(Pale(b.GetPixel(cx-(int)(320*u),cy+(int)((sy-540)*u))))yes++;
 if(yes==0)return null;
 const int W=600,H=64,X=615,Y=148;
 int shift=!Pale(b.GetPixel(cx-(int)(508*u),cy-(int)(359*u)))&&Pale(b.GetPixel(cx+(int)(391*u),cy-(int)(359*u)))?230:0; int[] p=Patch(b,X+shift,Y,W,H,W,H);
 int start=-1,end=-1;
 for(int y=0;y<H;y++){
 int n=0;for(int x=0;x<500;x+=7)if(Gray27(p[y*W+x])>=150)n++;
 if(n>=45){if(start<0)start=y;end=y;}}
 if(end-start<22||end-start>39)return null;
 var centers=new List<int>();int first=-1,last=-1;
 for(int x=0;x<W;x++){
 int dark=0;
 for(int y=start+5;y<=end-5;y++)if(Gray27(p[y*W+x])<133)dark++;
 if(dark>=2){if(first<0)first=x;last=x;}
 else if(first>=0&&x-last>7){
 int w=last-first+1;if(w>=23&&w<=47)centers.Add(X+shift+(first+last)/2);
 first=-1;}
 }
 if(centers.Count!=6)return shift==0&&u>=.97&&u<=1.4?CompactEnglish(b,p,start,end,X,u,readPlace):null;
 for(int j=1;j<6;j++){
 int gap=centers[j]-centers[j-1];
 if(gap<(j<=2?45:72)||gap>(j<=2?61:111))return null;}
 int edge=centers[5]+(int)Math.Round((centers[5]-centers[4])*.89);
 if(edge-shift<1100||edge-shift>1240)return null;
 int top=Y+end+1;
 double pitch=(515-top)/5.0;
 var levels=new int[5];int[] band=new int[48];
 for(int j=0;j<5;j++){
 int[] bar=Patch(b,centers[0]-20,top+(int)(pitch*(j+.32)),440,6,48,1);
 for(int k=0;k<48;k++){int c=bar[k];band[k]=(c&255)+((c>>8)&255)+((c>>16)&255);}
 Array.Sort(band);levels[j]=band[24];}
 int row=Array.IndexOf(levels,levels.Max());Array.Sort(levels);
 if(levels[4]-levels[3]<26)return null;
 int ally=0,enemy=0;
 var teams=Patch(b,640+shift,220,420,640,32,16);
 for(int i=0;i<512;i++){
 int c=teams[i],r=c>>16&255,g=c>>8&255,blue=c&255;
 if(i<224&&(blue-r>23||r-g>25||g-r>24))ally++;
 if(i>=320&&(r-g>26||blue-r>26))enemy++;}
 if(ally<122||enemy<96)return null;
 var l=new BoardLayout{centered=shift>0,variant=5,columns=centers.ToArray(),lineY=top+(int)Math.Round(pitch*(row+.5))-4,row=row,z=u*16/15,edge=cx+(int)Math.Round((edge-960)*u)};
 l.x=l.edge+(int)Math.Round(30*u-798*l.z);l.y=cy-(int)Math.Round(383*u);
 l.first=cy+(int)Math.Round((top+pitch*.5-540)*u);l.step=(int)Math.Round(pitch*u);
 if(readPlace&&!l.centered)l.place=ReadMapHeader(b,5);
 if(HasBanStrip(b)||RankBadges(b))l.kind="竞技";
 return l;
}
static class ScoreFont{
 public static readonly string[] source={
 "4AAAAAQIFBQIAAQAAAAYLDQ4IAwEAAAEJDA0OCAMBAAEECwwNDggDAQAECQsMDQ4IBAEBCAsICQ0OCQQCBQoLBQYNDgkEAgkLCQUIDg4LBQIKDAwKDQ8ODgkCCgwNDg4ODg0LAgQGBQULDQ4MBgIAAgICBw0NCgMBAQICAgULCwcDAQAAAQEBAAABAQE=",
"3AAADCAkGAQABAQULDQ4ODg0HAwMJDQwKCQwODAcDCwwJBAMIDQ0KBAECAgQFCQ0NCwUBAQIGCgwOCwUEAQEDCQ0ODQgDAwEBAgQIDA4NCAQCAgIDBAcLDgsFCQoGAwIECQ0LBgoMCgUDBgsNCgUIDg0MCwwODggDBAsNDg8ODQkEAgABAQEBAQEBAQE=",
"1AQAAAAABAQAAAAEBAQIDBQQAAQEBAgUKDg8JAQICAgcKDQ0PCQECAgMJCwwMDgoBAgICBggJCw4KAQICAQICBAoOCgECAgEBAQMKDgoBAgIBAQEECw4KAQICAQEBAwsOCgECAgEBAAMKDgkCAgIBAQADCg0JAQICAQEAAwoNCQECAQEBAAMICgcBAQE=",
"1AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQQICwwIAwIBAQQJDAwMCQQCAQAHCwsMDQkEAgEBBggGCQwJBAICAAMDAggMCAQCAgABAgIIDAgEAgIBAQEBCAwIBAICAQEBAQgMCAQCAgEBAQEGDAkEAwIBAQEBBwwJBAMCAQAAAQYLCAQDAgEAAAAGCwgEAwI=",
"2AQIDCAoJBgQDAgIIDA0MDA4LBgIFCwwIBgcMDQsBBwsLAwICCw0NAgUIBwMCAgwNDQICAwMBAQQLDQsDAQICAQQICwsGAwECAQUKDAoHBAIBAgMLDAsGBQQCAQQJDQwIBAMEAQQJCw0LBwcGBQEKDQ0ODg0NCwsCCQoKCwoLCwoJAgIBAQEBAQEBAQE=",
"0AgEBAwcHAwABAQICCAwMDAwKBAMCBgwNCwsMDQsDBAsMDAUECg0NBwULCwkDAwgMDAkHCwsIAwIFCwsLCAsLCAMCBQsLCwYLCwgDAgULCwsGCwsIAwIFCwoLBQsLCAMDBwsLCQMKDAoFBQoLCwcCCAwMCgsNDQkEAgQKDA4ODQsFAwEBAgMDAwMDAgE=",
"1AQEBAAABAQEBAQEBAQEBAgIBAQEDAwQIDQ4IAgICAwUJDA0OCAICAgUJDAwMDggCAgIEBQgKCw4IAgICBAMDBgsOCAICAgQDAwULDQgCAgIEAwIFCg0HAgICAwMCBAoNCAICAgIBAAMJDQgCAwMCAQADCQ0IAgMDAgAAAwkMBwICAgIBAAMICwYCAgI=",
"1AgEBAQEBAgICAgIBAQEBAQECAgIBAgUJDAwJBAICAgUKDAwMCgQCAgIICwsMDAkEAwIBBgkHCgwJBAMCAQMFBQkMCQQDAgECAwQJDAkEAwICAgMDCQwJBAMCAgIDAwkMCQQDAgEBAQMIDAkEAwIBAQEDCAwJBAMCAQEBAwgMCQQCAwEBAQIHCwgEAgM=",
"8AQICBwoJBQMCAgIHDAwMDA0KBgMECgwIBgcLDAoEBgsNBgMECw0MBAULDQcFBAsNCwUBCAwLCgkMCwcEAgcLDA0NDQsGAwULDAoICAsMDAQHCwsHBQUICwwECQwLBgUFBwwNBQgMDQgGBgoNDQQHCw0MCwwNDgsEBAgLCwwMCwoGBAMBAAAAAAABAgE=",
"9AgIBBAcGAgECAgMFCQwNDAsIAwMECgwMCgsNDQcDBw0MCQUGCw0MBAkNDAgEBAkMDQUJDQwIBAUJDA0FCQwNCQQFCw0MBwUKDA0LDA0NDAgCBQgMDAoMDQwIAgIDBQYFCQ0NBwUKCQgGBgoMDAYFCwwLCgsMDAgEBAYLDQ0NDAoEBAEBAwMDBAQDAgI=",
"9AQECBAYFAgEBAQMGCQwMDAsIBAMGCg0LCQoNDQcECQwMBwQECg4KBQkNCwYDAgkNDAYJDQsGAwMJDgwGCQ0MBgIECg0MBgYLDQsKCgwNDAYEBgkLCwkLDQwGBAQEBQUECQwLBgcJCgcEBQoMCQUHCw0LCgoMCwYEBAgMDQ0NDAkFBAIDAwQEBAMDAgM=",
"7AgIBAgICAgICAgICAgICAwMCAgIFBgcHCAgHBwQCCQsMDAwMDQwHAwUHBwcHCg0MBwQCAgICAwkNCwYFAgICAgQKDQkFBAEBAQIGCwwIBQQCAgEECQwKBgQDAgEBBQoLCAQEAwEBAgcLCQUEBAMBAQQJDAcEBAMCAQEGCwwGAwMCAgEDCAwKBQICAQI=",
"2AQIDBwkHBAMCAgMJDQ0NDA0LBgQHDAwKBwkMDAkFCQwLBQIFCw0MBgcJBwQCBQsNCwYDBAQDAgYLDQoEAgMDAgMJDAsGAwEBAQMJDAwGAwMBAgIHCwsIBAMDAQMIDAwJBQMDAwMJDAwJBgYGBAQHDA0ODAwNDAoHBwsMDA0NDQwKBwABAQEBAAAAAQE=",
"4AAEBAQIFBQIAAQABAQYKDQ8HAgEAAAEJDA4PBwIBAQEFCgwNDwcCAQEFCwsLDQ8HAgEBCgsHCQ0PBwMBBQsLBQcNDgcBAQkKCQQIDg4JAwEKCwsJDQ4OCwYBCQsMDQ0ODw8LAgQGBQULDg4MBgIBAgMCBw4OCQIBAQICAQUMCwcDAQEBAQEBAAAAAQE=",
"4AAABAQECBAMBAQAAAQUJDg4JAgIAAAIHDA4OCQICAAAFCw4ODgkCAgACCAwNDg4JAgIBBg0NDA4OCQICAwkKCAkNDgkCAggNCgYHDQ4KAwIKDQwJCw4ODAUCCw0NDQ0ODQ0KBgQHBwcKDg4LBgQCAgIDBw0NCQEBAgICAwcMDAgCAgEBAQEBAQEBAQI=",
"1AQEBAQEBAQEBAQEBAgMFBQMBAQEBAgQJDQ4KAgIBAwYJCw0OCgICAQMJCwwNDgkCAgEDBggKDQ4JAQIBAQIDBwwOCQECAQECAgULDgkBAgEBAgEECw4JAQIBAQEBBAsOCQEBAQAAAAMLDgkBAQEAAAADCg4JAQEBAAAAAwoNCAEBAQAAAAIHCQYBAQE=",
"1AQEBAQEBAQEBAQEBAQICAgIBAQEAAAMICwwIAwEBAQQICwsLCAMBAQEHCgsLCwgDAgEBBQYFCAwIAwIBAQICAgkMCAMCAQEBAgIJDAgDAgEBAQECCAwIAwIBAQEBAQgMCAMCAQEBAQEHDAgEAwIBAQEBBwwIBAMCAQAAAQcLBwMCAQEAAAEGCgYCAgE=",
"2AAQGCgoKCQcEAgIICgkICQwLBwMFCwkEAwQKCwoCBgkIAwICCgsLAgIEBAQCBAsMCQIBAgIEBAgMCwYDAQICBAcLDAgEAwECAgYLDAkFAwQAAwUKDAkGBAQEAgYICwoHBQQFAwgLCwwLCQgICAMKDQwNDAsMCwoDBQUFBgUFBQUFAwMCAgICAgICAgI=",
"3AQECBQcEAQEBAQUIDAwNDQwJBgQJDAwJCAsNDAcECQsIBQUIDQ4IAwMDAwIECAwNBwMCAgMGCQsMCQUEAwQFCAsMCwcEAwMDAwUHCQwMCAQEBAMEBAcLDAsGCgoGBAMFCgwLBwoLCgYEBwsMCgYJCwwLCQsNCwcDBQkLDAwNDAgFBQIBAQEBAQEBAQE=",
"9AQEBBAYFAQEBAAQGCQoLDAwIBAMHCgwJBwgODAcECgwLBQMCDQ4KBAsLCgQEAgsMCwUKDAoEBAMMDQwECQwLBAMFDA0MBAUJDAsMCwwMCwQEBQgLCwkLDAsEBQQEBAQECwwLBAgKCQYDBQsMCQUHCw0KCAkMCgUEBAgMDA0MDAgEAwECAwMDAwMDAgI=",
"2AQEBBAYFAgEBAQEHCQwLCwsKBQQDCgsKCAoMDQkEBgsKBgQHDAwMBAgJCQQDBQwMCgUCAwMEAgYLDAkCAQICAwQJDAsGAgECAgMIDAsFAQIAAgIHCwwIAwMCAAEGCwwIAwQEAwIHCgoIBQUEBAMFCwoKCgkKCQcECQsLDQwMDAsJBwICAgMCAgMCAgE=",
"0AAAAAwUFAQAAAQEFCg0NDAwJBQQDCAwLCQkMCwgEBgsMBgQECQwKBAYKCwYEAwcLDAQHCgsFAwIHCgwFBwoLBQICBwoMBQcKCwUCAgcKDAUHCgsFAgIHCgwFBwsMBQICCAsLBQUJDAYEBAkLCgQDBwsJCAkLCwcEAwYKDA0NDAoFBAIDAwMCAgICAgM=",
"6AQEAAQQGAwAAAQMCBgsMCwwKBQMCBgsMCgoLDAkEAwoNCgYFCAsMBgQLDAoGBgYGBgQECwwNCwwLCQYEBAsNDQwNDQ0LBwULDAgFAwYLDAgFCw0IBQMFCQsIBQsMCAMCBQoLCAUKCwkFBAcLDAgEBwoMCQgLDAoGBAQIDAwMDAsFAwMCAgICAgICAgE=",
"4AQEBAQEBAQEAAAEBAgMLDg0KBAMBAQEHDg0NCgMDAgIDCw4NDQoDAwICBwsMDQ0KAwMDBwwLDA0NCwQDBQkLBQgNDQkDAwkLCwQJDQ0LBAQMDAwICw0NDgcEDQ0NDQ0NDQwJAwgIBgcLDQ0MBwQDBAMDCA0MCgMDAwQFAwYLDAgDAwEBAQECAgEBAQE=",
"7AQEBAQEBAQICAgEBAQICAgECAgIFBwcICAgIBwQCBwoLDAwNDg0GAwMFBgcGCw4MBgQBAgMDAwsOCgUFAQIBAwULDQgDAwECAQQJDAsGAwIAAQEFCgwJBQMCAAECBgsLBgMDAgABAggMCQQDAwIAAAQKDQcEAgICAAEHDAwFAwIBAgADCQwJAwIBAQQ=",
"2AgICBggHAwEBAQMJCw0NDg0LBgMGDA0LCQoNDgkFCg0LBgQHDQ4MBQkLCAUDBw0ODQYEBQQEAwcMDgoEAgMDAgUJDA0HBAICAgQJDg0HAgMDAgIHDA0JBAQEAQQIDQ0JBQMEBAMIDAwJBgUFBAQIDQ0NCwsMCwkGCg0NDg4ODg0LCAEDAwMCAgICAgI=",
"2AAEECQsLCQUDAgEGCw0NDg4LBQEGCw0NCwwODggCBwwNCQYECQ0LBQQJBwQDBAkMCgQDBAMDAwULDQkDAAEBAQIJDg4HAgAAAAIFDA4KBQIAAAIGDA4LBQQCAAIHCwwHAwICAgMJDQ0NCAUGBgMHDA0NDQ0NDAsFBwsNDQ0NDQ0KBQMGBwgICAgIBgM=",
"0AAIBBAgIBgQCAQADBwwMDA0KBAIBCAwOCQkMDggCAQwNCQMDBg4MAwENDAcCAgMNDAQBDQwHAwMDDA0GAQ4MBQQEAwwOBwEODAUEBAMMDgYADwwGBAMCDA4HAA8NCAMCAw0NBQAMDgoDAwcOCwQACAwOCgoMDgkDAAIGDAwMCwkEAwACAwYHBwUEAgM=",
"0AQADBAcIBQMCAgEDCAoMDQsJAgICCAwMCQoNDgQDBAsKCQMECQ0IAwcLCgUCAwcMCwQHCwsEAgMGDAwFBwsLBAIDBgwMBQcLCwQCAwYMDAUHDAsEAwMHDA0FBgwLBQIECQwMBAQLDAcCBQsMCgQCCg0JBwoNDAgDAAQJCgsLCgkDAgEBAwcHBgUFAgI=",
"7AAAAAAAAAAAAAAEBAgECAgIBAQEGBwkICgkKCQcGCQoLCw0NDg0JBwgJCgoLDA4OCAcCAgICBQoNDgYFAQECAAYKDAoDAwEBAQEIDA0HAgMAAAACCgwKBQMDAAABBQsMBQMDAwAAAQgODgQEBAMAAAEJDgsDBAMDAAAGCw4HAgMBAQABCwsLBQICAQE=",
"7AAAAAAAAAAAAAAAAAAAAAAAAAAAFBwgHCAgHBwUDCQsODQ0NDQwKBAoLDA0ODg4OCwQEBAQEBggMDQUDAQEBAQIIDAsCAgICAQEDCg0KAgICAQECBQwNBwAAAgEBAgkMDAUCAQEAAQYNDAcCAQEBAAIIDAsFAgECAQEFCwwHAwMCAQECBwwLBAIDAgE=",
"5AgIDBAMDAwMCAQQFCAoKCgoKBwQECgwNDAwMDQkEBQwNDAgJCQkGBAQMDAoHBgUFAwQDDQwLCwsKCQQDAgwNDAsLDQ0IBAEICggGBgoOCwUBAwUEAwMFDAsHAwQEAwMCAwsLCAUKCQUEAwQMDAcDCgwKCAgJDQoEAgYKDAwMDAsHAwECBwkKCQgGAwI=",
"0AAECBAcIBwUEAwABBQoMDQ0LBwMBBAkNDAsODgsFAggMDAgHCg0MBwMKDQoGBggLDQkDCwwJBQYHCg0KAwsNCQUFBwoNCwQLDQoFBQcKDQsECw0JBAUHCw0LBAsNCgUEBwsNCgMJDQoFBQkNDAYCCAwLCQoNDgsEAQMGCwwMDAsIAgEBAwcICQcFBAI=",
"0AQECBAYIBwQDAwECBQkLDQ0KBgQBBQoNCwsNDgoFAgcLCwcGCQwLBgMJDAkFBQcKDAgDCgwJBQUGCgwJAwsMCQUFBgoMCQMLDAkFBQcKDAkECwsJBQUHCw0KAwoMCQQEBwsNCQIIDQkEBgkMCwUBBQwLCAkLDQoEAAIGCgsLDAoFAgABAwYIBwcFAgE=",
"4AAEBAgMHCQUDAQABAQUKDQ4IBAEBAQIJDA0PCQMBAQEFCwwNDwkDAQAFCw0NDg4JAwECCAwKCw0PCQMBBQsMBgUMDgkDAQcLCwUGDQ4KBAEJCwkICw0ODQgDCgwNDg4ODw8LBAgKCQkMDg4NCQMBAgICCA0OCwUCAQEBAQMKDAcCAQEBAQECBAQDAgE=",
"0AQEDBggIBgMBAgEFCAwLCgwJAwIDCw0LBggNDQYCBAwMBwIDCAwMBAYLDAYEAwYMDQUHCwwGBAMGDA0FCAsMBgQDBgwNBQgLDAYEAwYMDQUHDA0GBAMGDA4GBQwNBwQDCA0NBQILCwkFBgwPCgQBCAsLCAoNDQYEAQEHCwwMCwcCAQECAQYHBwQCAwI=",
"0AQEAAwcIBwQEAgEABAkLDQ0MBgIBBAoNCQkLDgsEAQgNCgMDBQ4NBwIMDQsDAwMLDQsCDA0LAwMDCw0LAg0NCwQDAwsNDAIODQwFAwMLDQwCDg0LAwMDCwwLAg0NDAMBAw0NCwEKDQwEAwYNDQgBBQwOCAkMDgsGAQMGCwwMDQsHAwABAQMGBwcGAwM=",
"2AAEDBwgHBQMCAgEGCQwMDQwJBAMCCwwMCg0ODQgDBQ0MCAYIDQ0MBAYKBwQDBgwMDAUDBgQDAwcMDQwEAQICAgMJDAwIAwACAQEFCwsIBAMAAQEGCwwJAwMDAAIFCwsIBAICAwMHCwwLCAQFBAMHCwsMDAoJCQcECAwLDAwMDAsIBQQICAkJCAgHBQQ=",
"9AQMEBwgHBAMDAgIHCQwMCwoHBAMFCw0MCwwNCgYDCA0MBgUGDQwJAgoNDAMDAw0NDAEKDAwDAwQNDQwBCQwMBgYIDQ4MAQUKDAoKCw0NDAECBwsNDQsLDQwCAgUGBwcHCw4MAgUIBwUFBw0OCwIGCwsKCgsNDQgDBAkLDAwMCwcEAgMFBwkJBwYEAwI=",
"7AAAAAAAAAAAAAAAAAAAAAAAAAAAEBQYHCAgHBwUECQoMDA0NDQ0IBAkLDAwNDg4PCAQDAwQEBAoODgYDAgEBAQMJDAcDAgIBAQEGCwwFAgICAgICCQwLBQICAgICAgoLCgYDAgMDAgcMCwcFAwICAgQKDAkGBQMCAwIGCgsHBAMCAQICCAsKBQQEAgI=",
"9AgIDBQcHBAMCAgQFCQsNDQoGAwMGCgwLCgwNCwUDCgwMBwUGDA0JAwsMCwUDAgsNDAQLDAwFAwILDQwECwwNCAYGDA0NBAgLDQsKCw0NDQQFCAsMDAwNDQ0FBAYHBgcGDA0NBQUIBwQFBQwNCwQGCgoICQoNDAgEAwgLCgsMCwkFAwEEBwgJCQgFAwI=",
"0AQIBBQcJBwMEAwEBBAsMDA0KBAMBBQkOCgoMDQoEAAsMDAQEBQwMBQANDQkCAwIMDAcADQ0IAgMCDAwKAA4OCAQDAgwMCgAODggEAgIMDAsADg4JBAMDDAwLAA0NCgQCAwwMCQAKDAsFBAYNDQcABwwNCQkLDQwGAQIGCwwMDQoGBQICAwYICAgGBAQ=",
"0AAICBQgJCAQDAwABBgwLDQ4KBQMABwsNCAoLDAgEAAsLCQQDBAwMBQENDAcDAgIMCwUBDQwGAwMCCwwGAQ8MBQQDAwwMBwEODAYEAwMMDQgBDg0HAwMDDA0HAQ0MBwQCAw0NBQELDAkEBAcODAQBBwsNCQoKDgoDAQMGCwwMDAkEAwEDAgYJBwcFAwM=",
"6AAACBgoKCAQCAwACCAsNDQ0MBwIBBw0NCQoNDwsDAQkMCgMFBQ0LAwEKCgUGBwcJBgMBCgoICw0NCgQBAwwNDg0PDg4JAwMMDAwHBwoNDAYDDAwEAwMDDQwGAwwMBQICAw0MCQMMDAcEBAgNCwkDDA4NCwsODgsGAQIKDA4NDAkFAgECBQUHCQYEAwI=",
"3AQQHCQkHBAMCAgQICwwMDAoGAgIHCgoJCw0NCwQCCQoIBQYLDQwGAwUFAwEFCg0MBgQCAwIDCAwNDAYEAgICBwsMDAsGBAICAgcLDAsKBgUBAwMEBgkMCwcEBwcGBAQFCw0IBQsLCQYGBwsNCAUJCgoJCgsMDAcEBgkLDAwNCwcFAwMFCAgJCQcFBAM=",
"3AAIHCwwLBwQEBAMHCw4NDAoHBAMHCwsKCQsMCgYEBwoHBAQICwsIBgIFBQIDCAwLBwQBAgMECAoMCgUFAQIDBwsLCwkEBAECAwYKCwsKBQMCAgMDBAgMDAgDCAgEAwIECQwIAwsMCQYGCQwNCAMKCwwMCwwNDAgDBgoMDAwMCgYDAgMFBgYGBgUDAgI=",
"9BAIEBwkIBwQDAwQFCQwMDAwIAwIFCw0LCAkNDAcDCA4MBwQECAwLBQcNDQcEBAkNDQcJDQ0JBAYKDQ0ICA4OCwUIDA4OCQULDQwLCgwODggEBgkODgwNDQ0HBAUGBgUGCg0MBgQLCgcFBQsODAUFDQ0MCwoNDQoFAgULCwsMDAkEAwIBBQcIBwYEAwM=",
"8AgIDBgkKCAUDAwMECAwNDg4KBQMFCQwLCQoMDQoGBgsMCAQECQ0MBwcMDQkEAwgODQcHCg0NCgkLDQsHBgkMDg0MDAwIBQYJDAwMCwwNCgYIDAwJBgUJDQwHCA0LBwQEBwwNCAcMDAkGBgkLDAcHDA0MCgoLDAwGBAcLCwsLCwkEAgQFBwgICAcFAgE=",
"7AAAAAAAAAAAAAAEDAwMCAgICAQAGCgoKCQkJCQYCCAsMDQ0MDQ0IAgYJCgoKDA0OCQMBAQICBAoNDAcCAAECAQULDQsFAQABAgIHDA0JBAEAAAEDCQ0MBgMCAAABBgoNCAMDAQAAAQgMDAYCAwEAAAEJDAoFAgIBAAEFCw0IBAICAQADCQwMBgMCAgE=",
"3AQMFCAgHBAMDAgMICwwLDAoGAwMGDAwLCw0NCgUDCQwJBgYKDQwIBAcHBQMFCg0MCAQCAwIDBwsMDAgEAAECBgoMCwoGAwABAQYKCwsKBgQAAQIDBQgKCwgFBQUDAgMECAwIBQkKCAUFBQkMCQUJCwsJCQsMDAgFBgoLDAwMCwgFBAMHCAkJCQgFBAM=",
"4AAABAgQHBwUDAwAAAQMIDQwIBAMAAAIIDA4NCQQDAAEECwwNDQoEAwEDBw0NDQ0KBAMCBgsNDA0OCgQDBAkLCQoMDgsGAwgLCQYIDQ4LBgMLCwoHCg4ODAcDCgsMDA0ODg0JBAkJCAkMDQ0MCAMEBAQFCAwMCgUCAwEBAQQICQYCAgIBAQECBAQDAgI=",
"7AAAAAAAAAAAAAAICAgICAgICAQEGBwgICAgJCAUDCQsLCwwMDQ0IBAcICAgJCw0OCAQCAgMDAwkMCwcEAQEBAQMJDAcEBAEBAQEHCwwFAwQCAQICCQsLBgQEAgECBAsLCQYDAgIBAggMCwYFAQACAQQKDAkFBAEAAQEHCgsGAwMBAAECCAoIBAICAQA=",
"1AAAAAAABAAAAAQIBAQIEBwQCAgECAQQHCw0HAQIBAwQJCwwOBwEBAgQICgoMDgcBAQIFBwgKDA4HAQECBAMEBgsOBwEBAgMCAQUKDQYBAgICAgIFCg0HAQICAAABBQoMBgECAgAAAQUKDAYBAgIAAAEECQwGAQICAAABBAkMBgECAgAAAAIHCgUAAQE=",
"8AQEDBQcHBQMCAgEECQsMDAsIBQMCCQ0MCQoMDQkDAgsLCQYFCA0LBAILCwkEBQcNDAUCCwwLBggKDQoEAQgLDQsMDAwIAwEHCwwMDAwMCQMECgsIBwcIDQsHBgwKBQQDBAwMCgYMCgUEBAUMCwkDCwsJCAgJDAsHAQcLCwsLCwsHAwEDBggJCQgHAwI=",
"3AQIEBQUEAgIBAQMHCwwMCwgGAgIHCw0LDA4NCgMCCgsJBwgMDg0EAggHBAMHCw0NBQMEAwIDCAwNDQUDAgECBgsMDQsEAwEBAggLDAwKBAMBAQIFCAsMCwYEBAQDAwUICwwHBAkIBQQFBwsMBwUJCQkHCAoNDAUEBwkLCwwMCwkEBAMHCQoKCggFAwM=",
"9AQIEBgcGAwMCAwEGCQsLCwkGAwMFCgsLCgsNCgUDCAoJBQQHDAsIAwoLCQMDBQwNCgIKCwkDAwYNDQoCCAsKBgYKDg0LAwYKCwsKDA0NCwIDBwsNDAsMDQsDAgQGBgYHDA4LAwQIBwUFCAwNCQQGCgsKCgsNCwYFAwgKCwsLCQUDAwIEBwgIBgUCAgI=",
"3AgIFBwgIBgQDAwUHCgsMDQsIBQQJCwwLCw0ODQcECgwLBwUJDQ4JBAcJBwQDCAwOCQQEBAQEBgoODQcDAgIDBgoMDQoFBAIBAgYJCwwLBgMCAQIDBAcMDgkEBgUDAwMFCw0LBQsMCQYFBwsNCwULDQwLCgoMDAoFBQkLCwsMDAgFAwIEBggJCQgEAgI=",
"6AwMDBQkLCQUDAwMDBgsNDg4MBgIEBgsNCgoLDgsEBAkLCQMEBgsLBQULCwoFBgcIBwMGDAwNDAwNCgQCBg0NDg0ODQ0KBAYNDQwJCAoNDAYGDQwKBAMFDQ0KBQ0MCgMDBQwNCwQLDQsFBQgMCwgECQwMCgsMDAsHAgMIDAwMCwgEAQIDBAYHCAYDAgE=",
"1AQEBAQEBAQEBAQABAAIEBgQDAgIAAQIICwsIBAMCAAMIDQ0NCQQDAgEHCw0NDQoFAwIBBgsMDQ0KBQMCAAIECAsNCgUDAgABAQQLDQoFAwIAAQEECg0KBQMCAAAAAggMCQUDAgAAAAIIDAkFAwIAAAACCAwJBAMCAAAAAggMCQQDAwABAAIICwcDAgE=",
"2AAIGCw0MCAQCAgIHCw0NDQ0KBAIHCwwLCQsNDQkDCAsJBgIFCg0KBAYJBgIBBQsOCwUCAgICAwcMDgoEAQEBAgYLDQwGAwEBAQQKDQsIBAMBAQQKDg0IBAMDAAMKDQsIBAIDAwQIDQ4NCwcHBgMICw0ODg4NDQoFCAoLDA0NDQ0KBAMEBgcHCAcGBQI=",
"4AgICAgUICAYDAwIBAQQJDQwJBAMCAgIHDA0NCgUDAgIGCgwODQoFAwEECgwMDg4KBQQDBwsKCg0NCgUEBgoLBwcMDgoFBAkMCgcHDA4LBgQLDQsJCgwNDQkFCwwNDQ0NDg4LBwgJCQoMDQ4NCgYDAwMECAwNCwYFAQEBAgQICwgFBAEBAQECBAUEBAQ=",
"8AgIECQsKBwQDAwIGCg0NDA0KBQMCCwwMCQkODgsDAgwLBAUFDA0MAgIMDQQFBw4NDgICCQ0LCAgODgwDAgcMDQ4ODwsHAwIKDAwMDAwMCgMHDQwFBQYIDQ0ECgwMBAUFCA0NBgoNDQgGBwsODQQIDA0MCgoNDgwDBAcLDAwMDAkFAgQEBAgJCQgEAwM=",
"2AwIECQwMCgYFBAMFCg0ODg4MBwMGCg0NCgoMDQsGBwwLCQUECQwMBwcKCAUDAwgNDAgFBgYEAwUKDAsHBQUEAgQJDQwIBQQEAwIGCwwKBQQDAwQIDA0KBQMDAwQICwwKBQIEAwUJDQ0NCwcGBgQHDA0MDAwMDAoGCAsMDAwMDAwLBwYHBwcHBwcHBgQ=",
"7AgICAgICAgICAgICAgICAgICAgIHBwcHCAgJCAYEDA0NDA0NDg4JAwsMDAsLDA4OCwMEBAMDAwcNDQoEAgICAgMIDQwHBAMCAQMHCw0KBQUCAgECCA0MCQUFAgIBBAoMCwYGBQICAQQLCwYDBAMBAQIIDAkDAwQDAQADCw0JAgMDAwEBBQsLBwMDAwM=",
"1AAAAAAAAAAAAAAABAAIGBwUDAwIAAAIICwsHAwMDAAQIDA0NCAQCAwAHCQwMDAkEAQIABQkKDAwJBAIBAAEDBgoMCQQCAQABAQMJDAkEAgEAAgMFCgwJBAIBAAEBAwkMCQQCAQABAQMJDAkEAgIAAQEDCQsIBAICAAEBAwkLCAMCAQABAQQJCwcCAgE=",
"2AQIFCQoLCQYCAgMHCwwMDAwKBgIHCwwKBwgLDQoECAsJBQMDCA0MBQYJBwMBAwkNDAUCAwQCAgYLDQoEAAEBAQUKDAsGAgEBAgQJDAsIBAIBAQQKDAwIBAICAQQJDAwJBAEBAQUKDAwLCQcGBQMJDAsMDA0MDAoEBwoLCwwNDAwJBAMEBgYGBgUFBQM=",
"4AQEBAAQFBwUDAgEBAAIICgsIAwICAQIHCwsNCgQDAgEFCQwMDQsFAwIECQsMDA0KBAMDBwsKCwwNCgQDBgsLBwgMDQkEAwoMCQYGDA0JBAMKCggGCQwMCgUDCgsLCwwNDQwIBAgICgoLDA0LCAQDBAQECQsLCgUEAgIBAQUICQcEAwIBAQECBAUDAgI=",
"9AAEDBgcHBAICAgIECAsLDAkGBAMECQsJCQoMCgYDBwsIAwQHCwsGAggLBwECBgsLBwIICwgDAwcLDAcCBwsKBwYJDAwIAwQKCwoJCgwMCAIDBwkLDAsLDAgCAwUFBQcJCwwJBAQHBgQFCAsMBwMFCAkICQoMCwYDBAcKCwsLCQYDAgMFBwgIBwUDAgI=",
"5AwMGBwYGBwYFBAIECQoLDAwLCAUDBwwMCwoKCggFBQkLCAQDAwMDAwUKCwkGBwcFAwMGCgwMCgsMCgYDBQkLDAoKDQ4LBwMFBgYGBwkLDAgDAwMDAwYJDQ0JBwoJBAMECA0OCQYLDAkFBgoOCwcGCgwNDAsMDAkFAQIGCgoKCgcDAgIBAgUGBgQDAgI=",
"2AwQHCAoKCQcEAgQICgkKCgsKBgIHCgoGBgcLCwkCCAoHAgIFCgwLAQUHBQICBQoLCwIDBAQCBAcLDAgCAwICAwcKDAsEAwMBAgUKCwoHAgMCAwUJCwkGAwMDAwYKDAsIBgQDAggLDQwLCgoJBwIKCwwLDAwMDAkCBggJCQoJCgoHAgIDBAQEAwQFBAM=",
"1AAAAAAEBAAAAAAEBAAMGCAQDAwEAAAMKDQ0HAwMBAAMJDQ4PCgUEAQIICw0NDgoFBAEBBgoLDQ4KBQMBAQICBAsOCgUDAgEBAAQKDQkDAwEBAQEECw0JAwMBAQEABAsNCQQDAgEBAAQLDQkEAwIBAQAECw0JAwMBAQEABAoNCQMCAAAAAAMIDAgCAgA=",
"2AQEGCQwLCAQDAwEGDA0NDg4MBQIGCw4OCwwODgoECgwMBgMGDQ4MBQkLBwQBBQwNDAYEBAQCAgcMDQsFAQIBAQQKDQ0HAwIBAAMJDA0IBAMAAAMKDQ0JBAMEAAMKDQ0IAwICAwQKDQ0NCQYHBQMKDQ0NDA0ODgsECgwNDQ4ODQ0KAwUHBwgICAcHBQI=",
"3AAIFCAgHBAICAgQICwwLDAoGAwIJCwwKCw0ODAUCCgsJBQUJDQ4IAgYHBQMECQ0OCAMCAgIEBwsNDQcDAAADCAsLDAoFAwAAAgcLDAwLBgMAAAEDBAkMDQkEBgYDAgIFCw0LBAoLCAQDBwwNCgQKCwsJCQsMDQkEBQoLCwsMDAgDAgEFCAkJCQcDAQI=",
"1AAAAAAAAAAAAAAAAAAADBgMBAQAAAAIFCgwGAQEBAAEGCw0OBgEBAQIHCgsMDQYBAQEDBwoLDA4HAQEBAQMFBgoNBgEBAQEBAQQKDQYBAQEAAQEDCQ0GAQEBAAAAAwkMBgEBAAAAAAMIDAYBAQAAAAADCAwGAQEAAAAAAwgLBQEBAAAAAAIICwUBAQA=",
"5AAMEBQYFBgYEAgAICQsLCwwMCQMADAwNDAwMDAkDAA0LCQcGBgYFAwANCwoIBwcFAwMADQwNDQsMCQQCAAwMDAkLDQ0JAgAHBwgFBgkNDAQAAgMEBAMDDA0HBAcFAwMCAg0NBwQMCgcEBAcODAgBDAwLCgoMDgsGAAUKDAwNDAoGBAACBAkJCQgFBAM=",
"6AAEBBwoMCQYFAgACBwwMDA0LBwIABwsMCQgNDQsCAQkLBAMDCAwLAgQLDQQEBwoJBQIFDA0ICQwMCQQBBw0ODQ4NDQ0KAgcNDQcHCAsNDQIHCw0DAwMHDAwDBgsMBAQECAwMBAULDQcGBwwMDAMECg0NDAwNDAoEAwQJCwsMDAkDAQMCAgcICAYDAwI=",
"4AAAAAQQHCQcEAwAAAAIIDA0KBAMBAQEFCwwNCwQDAQEDCgwMDQsEAwIECAwNDQ4MBQQDBwwLCwwODAUEBgsMCAgLDgsFBAoNCwYHDA4MBgQNDQwJCw0PDQkEDAwMDQ4ODg4LBAgJCAgLDQ0MCQQDAwMDBQwMCwUDAgEBAQMHCQcDAwEBAQECAgQDAwI=",
"1AAAAAAAAAAAAAAABAAIEBwQDAwEAAAEICgwIBAICAAIIDQ4NCgQCAQAHCw0NDQsEAgEABgsMDQ4JBAMCAAIFBwsNCQQDAgAAAQMKDQkEAwIAAQEDCQ0JBAMCAAEBBAoNCQQDAgABAQQKDQkEAwIAAQEDCQwIBAMBAAEBAwkMCAQDAgAAAAIIDAgDAgE=",
"8AAEFCAkJBgQEAwEFCw0NDQ0KBQQFCg4MCgwODgoFCQsMBwUHDA4NBggLDAcEBwwNCwUFCgwLBwkNDgoFAggMDQ0NDQwHBAQJDAwMDQ0MCQUJCwsHBQcMDgwGCwwKBQQFCQ0NBwoMCwYFBgsODQYJDAwKCQsNDgwFAgkLCwwMDAoGAwEDBwgJCQcFAwI=",
"4AAAAAAQICAUBAQAAAAIIDAsGAQEAAAIHDAwNBwEBAAAECgwNDQgBAQECCQ0MDQ4IAgIBBQsMCwwOCQICAwgMCQgMDgkCAgcLCgcHDA8JAwIKDAsJCg0PDAcECgsMDg4ODg4MBwcJCQkLDQ4LBwQCAgICBgsNCQICAQEBAQQJCgUBAQEBAQECBAUDAgI=",
"2AQEFCAsLCAQDAwEFCw0MDA4KBgIFCw4LCgsODQgBCQsKAwIEDQ0KAgkLCAICAg0MCwEEBQUDAgQNDQsBAQICAgQJDgwHAgIBAQMIDA0KAwIAAAEHCwwKBAICAAIJCwsIAwICAgQJDQ0LCQUGBQEJCwwMDQwLCwkBCgwNDQ0NDAwJAQQFBgcHBwgHBQE=",
"7AAAAAAAAAAAAAAAAAAAAAAAAAAAEBgcHBwgIBgUFCAsNDQ0NDQwHBQgKCgoLDA0NBwQBAQIDBQsNDQcEAAABAQULDQoGBAEBAQEGDA0HBAQAAAAACA0JBAMDAAAAAgkMBwMDAwEAAQcNDAQCAQEBAQEIDAkDAwIBAAEECQsGAgIBAAADCAoJBQMCAQE=",
"4AAEBAgUICAYDAQEBAQQKDQwIAwIBAQMIDA0NCQQCAAEFCgwNDQkEAwADCQ0MDQ0JBQMCBwsLCgwNCQQDBAoLCQgLDgkFAwcLCggICw4KBgMKDAoICQwODAgECgwMDA0ODg4KBQgJCAkLDQ4OCQUDBAQECAwNCwYEAwICAQQICgcEAgICAQECBAUEAwI=",
"1AQEBAAICAgIBAAICAgMHCAYEAwEBAgUJDA0KBAMBAgQJDQ4OCwUEAQMGCw0NDgsFBAEDBAgMDQ4LBQQCAwMECQ0OCwUEAgMDAwcMDgsFBAIDAgIGDA4LBQQBAwICBQwOCwUEAQQCAgUMDgsFBAEEAgIFCw0LBQMAAwICBAsMCgQDAAICAQMHCQYDAgA=",
"5AwQFBgcHBwcDAwMJCwsMDAwMCAMECw4JCgsMDQkDBAoLAwMEBQUEAwYLDQQGCAgGAwQHDQwMDQ4NCwQCBgsMCgkKDQ0KAgMEBgQEBQwMCwICAQICAwMJDAwCCAoIAwMCCgwNAgoMCwUFBw0MDAMGDAsLDA0ODQoDAgQKCwwMCwgDAwICAwUHBwUDAwM=",
"1AAAAAAAAAAAAAAAAAAMGCAUDAwIAAAIJDA0IAwMBAAMIDg4OCQQDAQEHCg0NDgoEAwEBBgoLDQ4JBAMAAQEDBgwOCgQDAAABAAUKDQoFAwEBAQEECw4KBQQDAQEABAsNCQQDAwEAAAQKDQkEAwIAAAADCg0JBAMBAAAAAwoNCAQDAQAAAAMJDAcCAgE=",
"9AQIFCQkIBQICAwIGDA0NDQsHBAQHCw4LCwwODAYDCwwMBwUIDQ4KBAwMCwUDBg0ODAUMDAoFAwYODgwECwwMCAgLDg8MBQYLDQwMDA4ODQUDCAsMDQ0ODg4GAwYGBQUHDQ4NBgYJBwQECA0OCgQICwsKCwwODgkEAwkMDA0NDQcDAgADCAkKCgcDAQI=",
"5AQIFBwcHBwYGBAIICg0ODQwMCwUECwwODQ0MDAsFBQsLCgUFBQQFAwYMCwsFBwcEAgMGDAsMCwwMCQIBBgwMDAoMDQ0JAwIHBwYEBgsMDAYBAQEDAwIIDQwIBggIBAICBw0NCQcLCwoGBwsODggECwsNDAwNDQ0HAQQMDQwNDQoFAwABBQgJCQcEAgM=",
"2AQEFCQ0NCQQBAgIGDA4ODg4MBQEGDA8MCgsPDgkBCQwMAgEEDg4LAQcKCQABAg4ODAECBAQBAgQODgsBAQEBAQUKDw0GAgIBAQMKDg4KAgMCAAIHDA0KAwIDAAIKDAwHAgMCAwUJDQ0NCgUHBgILDg0NDg0ODQoBCwwNDA0NDQ0KAAYGBwcICAgHBgE=",
"8AAIDBggHBgQCAgAGCQ0MDA0KBgMACwwOCgwPDgsDAA0LCQcICw0NBAAODAgGBgkNDQUADA0MBwgLDgsEAAgMDgwMDQwIBAEJCw0NCwwMCgMEDAsICAYGDQ0GCA0LBgYFBA4NCQcNCwgHBQYODAkDDQ0MCgkKDQwGAQcLDAsMDAsIAwECBQgJCgkGBAM=",
"1AAAAAAAAAAAAAAAAAAIEBgUDAwIAAAIHCwwHAwMCAAIHDQ4OCAQDAgAGCgwNDggEAwIABAgKDA0IBAMCAAECBAoNCAQDAgABAAMIDAcEAwIAAQEDCAwHBAMCAgEAAggMBwMDAQEAAAMIDAcDAwECAQEDCQwIBAMCAgEBAwkMCAQDAgIBAAMIDAcDAgI=",
"8AQEDBwkJBwQDAgIDCA0MDAwKBgMFCAwNCwsNDQkFBgsLCgYHCw4MBgULDAoGBgoODAcECQwMCgkMDQsGAgULDQ0NDQsHBAMGCw0MDQ0LCAUGCwsJBgcLDQwICAsKCAUFCAwMCAgLCwgGBwoNDQgHDAwMCgsMDg0IAgULCwsMDAsHBAECBggICAcGBAM=",
"3AwMFCAkJBgMDAwQICgwMDAwIBQMJCwsKCgwODAcCCwwJBQUJDQ0IAgcHBAIECQ0MCAIEBAMDBwsNDAcCAgMDBgsMDAoFAgMCAgUJDA0LBwIDAgMEBAcLDAkDCAcEAwMFCQwJAwsMCAUFBwsNCAMLDAsKCgwODggDBgkLDAwMCwcEAgMFBwkJCAYEAwI=",
"2AAIFCQsLCgcDAQIIDA0NDQ0LBQEGCwsKCQsNDgcABwwHAgIFCw0HAQUHBAEBBQsNBwIDAwICAwgMDAYCAQICAwYKDQsGAwECAgQJDAwIAwQBAgUKDQsIBAMEAgYLDAsHAwMDAwYKDQ0MCQYIBQIIDA0MDA0ODQgCBwsLDAwNDQwIAgMEBQcHCAgHBQI=",
"6AQICBgkJBwMBAgECBw0ODg0KBAMBBgwODAwPDgoEAwoNCgYGCg0NBgYMDAoEBgkLBwQHDAwMCgsMCwMCCAwMDg4ODg0JBAgMDQ4KCg0ODgcIDQ0IBAMJDg8JBw0NCAIBCA4OCgUMDAoEAwkODQgECwwMCQoMDQ0HAQQLDAwMDAwHAgEBBQgJCQkHAgE=",
"2AQEFCQwMCQQDAwIGDA0MDQ4LBgIGCw0JCAsODggCCQsKAgEEDQ0LAggKCAAAAw0NCwIDBAQBAgUODgoCAAECAgUKDgwHAgEBAgQKDQ4JBAMBAAIHCwwJBAICAAMKCwsIAwICAgQJDQ0LCQUHBQEKDAwMDQwMDAkBCgwNDQ0NDQ0JAQUFBwcHBwcHBQI=",
"8AQIDBgcHBQQDAgIGCQsMDAwKBgQDCwwLCgwODgkEAwwKCAYIDA4LBAMMCwgFBgoODAQDDA0KBwgLDgoEAwkNDgsMDQ0JBAMJDA4NCwwNCQQFCwoJBwYJDgsGBwwJBwUDBg4MCAcMCggFBAYODAgFDAsKCAgKDgsGAggKDAsLDAsIBAEDBgkJCQgHBQI=",
"2AQQHCgsLCgcEAgMICwsKDA0LBwIGCwoHBgkMDQgCBgkGAgIFCw0IAgMGBAMDBgwNCAICBAMDBAgMCwcCAgMDBAYKCwkEAgECAwYKCwkGAwIBAgUKDAoGAwIDAwYKDAsIBQQEAwcLDAwLCgkJBgMKDAwMDAwMDAcBCAoKCwsLCwsHAQQEBQUFBQUFAwE=",
"5AgIEBgYGBgcHBgIDCQwLCwsMCgcDBwwNCwsLCwkFAwkMCQYFBQUEAwQLDAsHCQgGAwMGDAwNDAwMCwcDBgsMCwkJDAwLBwQHBwYEBQoMDAkCAgICAgMHDAwKBggHAwECBw0MCgcLCwgFBQoNDAkFCgwLCwwNDQwIAgQJDAsMDAkEAgICBQgICAcEAgM=",
"1AAAAAAAAAAAAAAMBAQEEBgMBAQEDAQMHCwwFAQEBAwQJCwwNBgICAgUHCgoLDQYCAgIFBwkKCw0GAgICAwQEBQoNBgICAgMCAgMIDAUBAgIDAgIECQwFAQICAwEBAggMBgICAgIBAQIIDAYCAgICAQECBwwFAgICAgEBAgcMBgICAgEBAAEHCwUBAQE=",
"2AQMHCwwKCAUDAgMHDA0MDAwKBQEGCwsKCAkMDQgCBwoHAwIECgwHAgUGBAEBBQoMCAICAwMCAgYLDAcCAQEBAgUKDAsFAQABAQQJDAsIAwEBAgUJDAsHBAICAQUKDAsHAwMDAwUKDA0MCgcJBgQICwwMDQ0MDAgDBwoLCwsLCwsHAgIEBgYHBwcGBAI=",
"3AQMHCQoJBgMCAgUJDQ0NDgwIAgIKDQ4MCw0ODQUCCwsJBQQJDg0IAgkJBQMECQ4NCQIEBAQFBwwODQcCAQIECA0NDQsFAwEBAwYLDQ4MCAMCAgIDBAkNDQsECQgDAgMFDQ0LBAsLCAQEBw0NCwQLDQwLCgwODQsDBAwMDAwNDAgDAQEFCAkKCQcEAgI=",
"7AAAAAAAAAAAAAAECAgICAgICAQEGCAkKCQoKCQYDCQwNDQ0NDg4KBAcKCgsLDQ4OCgUAAQECBAkNDQgEAAABAAQKDQkDAgAAAAAGDA0HAgIAAAABCQ0MBgMDAAABBAsNCQUDAwAAAggNDAcEAgEAAAQKDQsFAwIBAAAGDA0IBAIBAQACCAwKBgMCAQE=",
"2AAEFCQwMCQQDBAEFDA0NDQ4MBgIFCw4LCgoODwoBCgsLAgIEDQ4LAggLCQEBAg4NDAIDBAQCAgQODwsCAAABAAMIDgwHAgEAAAIJDA0JAgMAAAIIDAwIAgIDAAIKDAsIAgECAwMJDQ0MCgUGBQEJCw0NDQwMDAkBCwsMDQ4ODQwKAAUGCAcICQgHBQI=",
"9AAIDBQYGBAMCAgEGCQsLDAsHBAMDCwwMCg0ODAcDBQwLCAYIDA0KAwcNCQYFBAgNCwUIDQoGBQMHDQsHBQ4MCQYHCw0MBwMMDQwJCw0ODAcCBwoNDAoKDgwGAgUFBwgHCA4MBgIHBgUFBgkNCgYDCgoJCAkMDQgEAgcLDAsMCwgEAwEDBgoKCQcDAgI=",
"5AQMFBgYHCAcGAgEICwwNDQ0LCgICCgwJCgwMCwkCAgoLBAMEBQUFAgIKDAUGBwcFAwICCwwMDAwNCQQBAgsLCgkIDQwKAgIFBgUFBQoLDAICAgMDAwQGDAwCBgkHAgIDBw0MAwgNDAYEBgsMCwMGDA0MDAwNDAoDAwYKDAwMCwYDAQMDBAgIBgYDAwE=",
 };
 public static readonly byte[][] patterns=source.Select(t=>Convert.FromBase64String(t.Substring(1))).ToArray();
}
[ThreadStatic]static int[] lineRuns;
[ThreadStatic]static byte[] ink28;
// Native 1440p scoreboard. Segment the ink before scaling to preserve thin strokes.
static class CompactFace{
 internal static readonly string[] keys={"9YAAG/PM5n3MgB37g//M//AMe4IEfeIAH",
"0/MM/D//wAzzAAzzAAzzAAzzADM/w8AM/",
"2eIAH/PM//3M4gAM4gAM44IEf+MEn////",
"3//APz/M8AwM8wAM/8AM/8APw//M///M/",
"3YAAG/P/5nz/A4A/+4A/+YAzAAPz5/M//",
"4gAM44AM++IM5mMM5nPM///P/gAM4gAM4",
"9/MM/n/M5B37gB/7//48/+AMY4AEeeIAH",
"3//APz/M8wAM8wAMP8AA8wAPw//M///AP",
"5/M///M//DMA//DPwAw/wAA/wz//8//M/",
"2/MM/////AwzwAA/wAA88wAMP/M//////",
"0+IEfh3M4AzIgAzLgAz4gAzIgh3M4+IEf",
"88AM////wD//w/M///M//D//wD8//wAAM",
"1/////wEcwAEcwAEcwAEcwAEcwAEcwAEc",
"38AM//8/zPA/wwA/8wA/8AP/wD///wAM8",
"1/////w/8wA/8wA/8wA/8wA/8wA/8wAEc",
"8/MM//z/AA/z5////////AzzAA/z/4AM+",
"9+IM//HPgB37gB37g/MM/gAMe4IEfeIAH",
"7/////w84gAM+4AEe+IEfeMABHPABBEAA",
"2/MEf/3M4hwMggAM44AEe4IEHeMD//MM/",
"8/MM////wD//w/MM/////D//wD///wAAM",
"0+IM//M/hHE7AB3zAB3zABMzhHM7/4AEe",
"1/////w//8A//8A//8A//8A//8A//8A//",
"7/////gMYgAEc8AEfcAAHOIADOOAABmAA",
"6+IEf+MEBHMAf//M/B37gA3I4h/M/YAAG",
"8/MM////wD//w//M/////A//wD/8/8AAP",
"38AM//P/wDw/A8A//8A//APzAD/z/8A//",
"3+IEf/PM5nwMg4AM+4AM+gHPgB/4//MM/",
"2+IEf/HM4h3M4gAM44AM+4IEHeMD/////",
"0/MM/D//wAzzAAzzAAzzAAzzADM/w/MM/",
"4wAM8wAM/8IM7iIM4juM4/w8YgAE4gAEY",
"2/MEfn/M5hwM4gAM4gAMe4IEHfMAH////",
"3/MM/////Aw/8wA//8A/wAD/wD//w/MM/",
"64AM++IEfeMA//PP//3/gB37gn//5/MM/",
"64AM++IEfeMA//MP//H/gB37AH/7h/MM/",
"5/M///M8DPMAP////Az/wAP/wD/////M/",
"0/MM/AzIgAzIgAz7gAz7gAzIgB3Ig/MEf",
"0/M//AzzAAzzAAzzAAzzAAzzADMzA/MM/",
"2/MEf/HMgBwIggAM44AM+4IEHeMD//MM/",
"58A//8A8DMMA//M//AA/wAPzwD////MM/",
"9+IM//H/gB37gH/7h/MM/gAMe4IEfYAAG",
"1/////w/8wI//+I//+I//+I//+I//wA/8",
"0wAAM//M/AzzAAzzAAzzAAzzAAzMw/MM/",
"3wAAM/P/zP8/AwA/88A//AP/AD/zz/M//",
"0+IEfh3M4AzLgAz7gAz4gAzIghEM4+IEf",
"2GIAB/PE//3M4gAM4gAM44IEHeMAn////",
"1////+I//wA/8wA/8wA/8wA/8wA/8wA/8",
"9/MM/n//5B37gB84//MM//AM+4AEeeIAH",
"6AAIg4IEf+IEH/MM/H/7hB37gB/45+IM/",
"0/MM/D/MwAzzAAzzAAzzAAzzAD/Mw8AM/",
"2YAAG/PP//3/ggA/4gAM44IEf+MHn/M//",
"1////////AA/wAA/wAA/wAA/wAA/wAA/w",
"7AAzA//8//wMY4AEeYAAGeMABHPABH/AB",
"4wAM88AM/8IM7uOM4juM//vP/gAM4gAM4",
"0/MEfB3IgAzLgAz7gAz7gAz4ghEM4/MEf",
"3/M//P//zDA/8wA/8wA/wAA/AD//w/M//",
"2/MM/hEM4BwIgAAI4gAM+4IMffMAH/M//",
"8////n//5A/z5n//////BHzzAn//5////",
"9/MM/H/7hB3zgB/7//48/+AM44AEeeIAH",
"2/MM/n//5Bw7gAA44gAM+4IMffMAH////",
"5/M//PMADDMA//MP8zA/wAA/wz//8//M/",
"0+IM/HM7hBHzAB3zAB0zABEzgnM/5+IM/",
"1////8A//AA/wAA/wAA/wAA/wAA/wAA/w",
"1////D//wAA/wAA/wAA/wAA/wAA/wAA/w",
"5/M//PMzDPMA//DPwAw/wAA/wz//8//M/",
"1/////4Ef+IEf+IEf+IEf+IEf+IEfwAEc",
"5/M///M//PMADPPD//w/wAA/wAz/w//M/",
"3/MM/P//zDw/wAA/8wA/8wA/AD//w/M//",
"3/MM/////Dw/wAA//8A/wAA/wD//w/M//",
"5+I//+I//GMAHfMD//A/gAA7ghE/4//M/",
"5+IM//MM/HMAHfMA//APgAA7ghE/4//M/",
"8/MM//P/wD//w/MM/////D//wD////MM/",
"0/MM/B3IgAzLgAz7gAz4gAzIg/MM/YAAG",
"38AM////wDw/wwA/8wA/8APzAD/z/8AM/",
"4gAM44AMe4IEfnMM5hEEY5////w8YgAM4",
"4gAM44AM+4IM/mIM5hEM4/////w84gAM4",
"8/MM//z/AAzzA////////AzzAA/z//M//",
"9+IEf/HPgB37gB37g/M//4AMYgIEfeIAH",
"2/MEf/HM4h3M4gAM4gAM44IEHeMD/////",
"38AM//P/ADwzw8AM/8A//APzwD////MM/",
"98AM////ADzzAD//w////8AM8wAMP/MAP",
"0/MEfAzIgAzLgAz7gAz7gAz4g/MEfGIAB",
"3/M//D//wDAz8wA//8A/wAP/A/////M//",
"0/MEfhEM4AzIgAzLgAz7gAz4ghEM4/MEf",
"3/M//P//zDA/8wA/8wA/wAA/A/////MM/",
"2/MM/hEM4BwIgAAI4gAMe4IEHfMIn////",
"7////BEIggAMe4AEe4IEHeIAHHMABB3AA",
"5/M//H/zBH/A///P//w/AAAzA//////M/",
"3//M/z/M8Aw8/8AM/8APwAD/w//////M/",
"0/MM/D//wAzzAAzzAAzzAAzzAD//w/MM/",
"0/MEfh3M4AzLgAz7gAz7gAz4gh3M4/MEf",
"5/M///M8ADMA/////AA/wAP/wD/8//MAP",
"0eIAHnMM5AzIgAzLgAz7gAz4gB3Ig/MEf",
"1/////w/wAA/wAA/wAA/wAA/wAA/wAA/w",
"1////+A/8wA/8wA/8wA/8wA/8wA/8wAEc",
"7/////w84gAMe4AEeeIAHeMABHMABBEAA",
"8/////z/AAzzA////n//5Azz4g////MM/",
"8/M///P/AD8zA/M///M//D/zAD8z/8AM/",
"2/MEf/3M4hzM4gAM44AEe4IEBGMD///M/",
"1/////48f+IEf+IEf+IEf+IEf+IH/+I//",
"5/MM//M8ADMAP//M/AA/wAP/8z/8//MAP",
"3/MM///PwDw/w8AM/wA/8AP/wD////MAP",
"0/MEf/3M4hzMgAzIgAz7gA3I4h/M/eIAH",
"9/MEf/3MgBzLgh3M4//M/4IEf+MEHHMAB",
"8/MM////wD//w/MM/P//zA//wD////MM/",
"58AM//M/zPM8D/MM/D//wAA/wAP////M/",
"5/M///M/zPM8D////wz/8AA/wAP////M/",
"38AM//P/zP8/wwA/8wA/8AA/AAPz//MM/",
"4AAIggAM+4AP++IM/nMM5n8///A84gA/4",
"88AAP//P8z//w//M///M/D//wD////MM/",
"6gAM44AEGYIAH/M//H/7hB3zgB87/+IM/",
"1////////8A//8A//8A//8A//8A//8A//",
"0YAAG+MP//E/gB3zAB3zAB0zgBM75+IM/",
"0+IEfHMIhBEzABHzAB0zABEzAHM7h+IM/",
"6gAEY8AEHcIAD/uEfj/M4h3/4h+88+IEf",
"44AEe4AEe+MM//HMYh3E+5/P/gAM4gAM4",
"9/MM/D//wD/zAD/z//8///A888AM/8AAP",
"9/MM/n/M5B37gB/4//8M//AMe+IEfeIAH",
"7//////M/gAEe4IEHeIAHeMABHMABB3AA",
"4wAEc8AEf8IEcyOEYjuE8zvP/wAEcgAEY",
"8//M/z/M8A/8///M///M8zzPw//////M/",
"9YAAG/MPhHH7gB37g/////AM4gAMe4AEe",
"0+IEfHM7hBHzAB3zAB3zAB0zAHM7h+IEf",
"0+IM//M/hHH7AB3zAB3zABM7hHM4/4AEe",
"2+IM//P/hHw7gAA7ggAM44IMHeMD/4A/+",
"6wAEccIADOOAf/uM/j//4h/84j+M/QAAE",
"3/MM//P/wDw/w8A//wA/8AP/wD///8AM/",
"8/MM//P/AD8zw/MM/////D//wD8//8AM/",
"3/MM//P/ADwzw8A//wA/8APzwD8//wAM8",
"7/////wMe4AEeeIAHeIAHHHAAB3AAAzAA",
"3/MM////wDw/8wAM8wA/8AP/wD/8/8AAP",
"9+IEf/E/gBH7gH/7h/M//gAMe4IEfYAAG",
"3/MAP///wDw888AM/wA/8AP/wD/8/8AAP",
"68AAP8MADPPA///M/Az/wA//wD/8/wAAM",
"0+IEf/HPgB37gB37gB37gB/7hH84/4AEe",
"3/MAP/zPwAw8w8AM/wAM8AP/wD/8/8AAP",
"4AAIggAM+4IMnGIIhBEIg/w/4gA8ggAM4",
"4gAM4gAM+4AMmGIIhnMM5nw/gAA44gAM4",
"5+IM/+IMhGIIH/MM/hE/4AE7gBP4///Ef",
"1/////////w//8A//8A//8A//8A//8A//",
"5/MM//MMzPMMD/MM/AA/wAA/wAP////M/",
"2/MEf/HM4h3MggAM4gAEY4IEHeMD/////",
"2/MEf/HM4hzMggAM4gAM44IEHeMA/////",
"2+IEf/HM4h3MggAM4gAM44IEHeMD//M//",
"0wAN+4AfzMMzDPMzDMAzDMDx+4zMAAxAA",
"3+IEf/EPgBA7g4AM+4AM+gH/gB87/+IM/",
"88AM//P/zP//w/M///M//D//wD///8A//",
"04AEe/MPhHM7BB3zAB3zAB8zhHM7/+IM/",
"38AM//P/wDw/wwA/8wA/8AD/wA////MM/",
"0/MAPD/MwAzzAAzzAAzzAAzwAD/Mw/MM/",
"64AM+4AEeeMA//MP5nP/BH/zhHM7h+IM/",
"3/MM/////AA88wAM/8APwAA/wD//w/MM/",
"4gAM44AM++IM5mMM5nHM4h/P/gAM4gAM4",
"2+IEfnM/5Hw7gAA44gAM+4AMGGIAB/M//",
"64AEeeIAHHMA//PP//3/gB37gn//5/MM/",
"5+IM/+IMBGMAf/MM/AA7gAE44hPM//MEf",
"08AAP//M/AzzAAzzAAzzAAzzAAzzA//M/",
"3/MM//z/wAw/w8AM/8A//AP/wD////MM/",
"3/MM////wDw/w8AM/8A//AP/wD////MM/",
"8/MM//P/wD8/w/MM//M//D//wD88/8AM/",
"4gAEY4IE/+MM/hEM4h3M4/w84gAM4gAEY",
"64AEeeMABHMAf//M/B3IgA34gB/I/eIAH",
"0YAAG/MM/BDLgA37gBz7gA37gBEIg/MM/",
"7/M///w/4gA844AEe4AEeeIABGMABB3AA",
"8/MAP///wD//w/MM/////D//wD////MAP",
"4gAM44AM+4IMhGEIgBPL5n//5AAIggAM4",
"4AAIggAM+4AM++IM/nMM5n////w84gAM4",
"4AAMwwAM/8AM//MM/D/Mwz////w/wAA/w",
"2YAAG/PE//3PggAM4gAM44IEHeMA//M//",
"8/MM/P//zD8/zPM8//PPwD//wP//z/MM/",
"0+IEfBEIgBzLgAz7gAz7gA34gBEIg/MEf",
"9/MM/HM7hB3zgB87//I//+A844AEe+IEf",
"0/MM/AzzAAzzAAzzAAzzAAzzAAz/w/MM/",
"4wAEc8AEf8IEbuOEczvE8z/P/wAEcwAEc",
"5/M//DMMwDPA//zP8ww/wAA/wz//8//M/",
"6+IEfeIAHHMA//PM5n3MgB3Lgn//5/MM/",
"2/MEfh3M4BwI4gAM4gAMe4IEffMAH////",
"5/M//PMADDPA///P8zw/wAA/wz//8//M/",
"2//Ef53M+gwM4gAM+4AMe4IEHHMAB////",
"5//M/P/ADD/A//wP8wA/wAA/wz//8//M/",
"5/MM/HMABHMAf/AE4gAPgAA7gh3M4//M/",
"7////hmM4wAMcwAEHcAADMIADDuAADuAA",
"5/M//PMADPPA//zP8ww/wAA/wz//8//M/",
"0+IM/HM7hH/7BH3zAB/zBH/zhHM7h/MM/",
"4wAEc8AEf8IEcyIEYiOEYjvH/wAM8wAEc",
"3/MM/////Dw/wAA8/8APwAA/wD//w/MM/",
"3/MM/z//8Dw8wAAM/8AP/8A/wD//w//M/",
"5/MM//MM/BMABHMA//AP4gA/ggAM4//Ef",
"5/MM//MM/HMABHPA//wM4gAPgh3M4//Ef",
"9+IM/HM7hB3zgB87nfI4/+AM44AEe+IEf",
"1AA/w/////w//8A//8A//8A//8A//8A//",
"4AAIggAM+4AM++IM/nMM5h////w84gAM4",
"4gAEY4AEe4IEfnMEZh3EY4/P//w8+4AM+",
"44AEe4AEe+MEZnEEYhHE4h/P/gAM4gAEY",
"5/M//PMMzDMA//MP8zA/wAA/wz//8//M/",
"3/MM/P//zDAz8wA/8wA/wAM/A/////M//",
"0/MEfBEIgB3LgBz7gA37gB34gHMIh+IEf",
"0+IM/HM7hBHzAB3zAB3zAB0zAHM7h+IM/",
"2/MEf/3M4hwM4gAM44AEeeMABHPD///M/",
"0/MM/z/M8AzzAAzzAAzzAAzzAAzzA/MM/",
"3/MM//8/wDA/w8AM/wA/8AP/wD8//8AM/",
"7/////w84gAMe4AEeeIAHfMABHHAAAzAA",
"9/MEf/3PgB37gh3/4/MM/4IEf+IEHHMAB",
"3/MM//M/ADAz8wAM8wA/8APzwD8//8AM/",
"4wAEcwAEf8IEcjuEYxmEc/w8cwAEYgAEY",
"3/MM////wDw/8wAM8wA/8AP/wD/8//MAP",
"0/MM//EPgBH7gB37gB37gBM7hHM4/+IEf",
"64AEe4IEHeMA/////B37gB/75n88/+IEf",
"3/MM///PwDw888AM/wA/8AP/wD/8//MAP",
"4gAM4gAM+4IMnHMIhh3M4/w84gAMggAM4",
"1/////w/8wA/8wA/8wA/8wA/8wA/8wA/8",
"94AEe/MPhHH7AB37g/M//+AM4gAMe+IEf",
"18A///w//8A//8A//8A//8A//8A//8A//",
"38AM//PPwDz/wwA/88A//AD/wA////MM/",
"8+IEf/MP5nE/4/MM//MM/BH7gB87//MM/",
"6gAM44IEHeMAB/MM/H/7hB37gB/7//MM/",
"8+IEf/PM5n/Mh/MM//MM/h3PgB/4/+IM/",
"4gAEYwAM8wAM7uIM7iIM4/vP//w84gAM4",
"3/MAP//P8zz/wwAM88A//AA/wAP///MM/",
"8+IEf/PM5n3Mg/MM//MM/h3PgB84//MM/",
"58A///M/zPM8D/M//D//wAA/wAP////M/",
"0+IM/HM7hBHzAB3zAB3zAB0zAHM7h+IEf"};
 internal static readonly byte[][] masks=Array.ConvertAll(keys,x=>Convert.FromBase64String(x.Substring(1)));
}
static class NativeFace{
 internal static readonly string[] keys={"1/P///w/+4A/+4A/+4A/+4A/+4A/+4A/+",
"38OB//ufxAA/44Ad+4Af+AA/wD////sc/",
"1//P//wP+4A8+4AP+4A/+4A/+4A/+4A8+",
"2+OA//3dwBwdwAAc4gAM+8AEPeMAf/v//",
"4gAM4wAM+4AM/uMM5nMM4/v//gAc4gAM4",
"2/OB///f4Dw/wgA94gAc84AMPfMA3/v//",
"6gAEf8IAHHOAf/vN//3fwB37gB/d//IMf",
"58Of//u8BHuAf/mf+5g/wAA/wAf///+cf",
"4AAM8wAM+8AM7uMM5nMM4/v//gAM4gAM4",
"5+If/+OcBHuAf/mf+5g/wAA/wAf///+cP",
"2/PA///d4gw/4gAd8wAc84AAPfOAH////",
"1/PP//w/+4A/+4A/+4A/+4A/+4A/+4A/+",
"6gAEf8IAHfMAf/vd///fgB37gD+9//IMf",
"1////4A/+4A/+4A/+4A/+4A/+4A/+4A/+",
"7/////w94wAc84AAO4AAHfMADHuABD/AA",
"98MF//u/gD37gD+75ns9/+Ac44AEf8IAP",
"08MA//nNwBzdgAzbgAz7gA3ZwB/d+/sMf",
"5/Md/HMABHMAP/uN+gA/wAA/4gP9//+MP",
"7////gAc8wAM84AAOcMAHPOABHuABD/AA",
"68AEPeMAHfOAf/vN/B3/gB35wB/d//sMf",
"64AEP+MAHfMAf/uf/D37gB/7gD+7//Ic/",
"14PP//w/+4A/+4A/+4A/+4A/+4A/+4A/+",
"5/Md/PMADPMAP/Mf9gA/wAC/wAu///8cP",
"64AAPcIADOMAP/ON/DvfwD+9wDud//IMf",
"5/Md/PMABHMAP/ON9gA/wAA/4gP99/+MP",
"08ME//OfwD37gB37gB37gB37gDu9//Icf",
"7+O///gd4gAMe4AEP8AAPeIAHHOAADnAA",
"28OB///f4Dz/wgA94gAd84AMOcMAH/v//",
"1////4A/+4A/+4A/+4A/+4A/+4A/+4A8+",
"2+OA///dwB3dwAAd4gAc+8AEP+MAH/v//",
"38OB////wBg/w4Ad+4Af+AA/gD//5/o8f",
"98MB//u/gB37gDu7xHu//+Ac44AMe8IAP",
"5/Md/HMABHMAP/uN/gA/wAB/4gf99/+MP",
"5/u9/HuABHuAP/uf+AA/wAA/wAP/+/+cf",
"08MA//ufwB37gB37gB37gB37gDu95/IMf",
"04IA//ON5DvdgB37gB37gB+5wDud5/IMf",
"3cOA//vd4jAd44Ac+4AN+gA/wj/99/sc/",
"64AEf+IAHeMAf/uf/Dn7AB+zgDu7//Ic/",
"28MA//vdwBzdwAAd4gAc44AEf+MAH/O//",
"88OB////wD//w/+d//vd/D//wD//5/+cf",
"98MF//ufgD37gD+7xHu//+Ac44AMe8IAP",
"4wAM84AM/8IM/uMM5juP//+9//gc4gAM4",
"7////gAd8wAc84AAOcMAHPOABHuABD/AA",
"7//9/gAc4gAMe4AEP8IAHfMABHOAADnAA",
"88OB////wD//w/u9//uf/D//wD//5/u9/",
"28MA//ufwD27gAAdwAAc44AMf8IAH/O//",
"2cOA//vd4B3dwAAd4gAc44AEP+MAH/v//",
"64AEPeMAHfMAP/uN/D3/gB/7gD+55/Mc/",
"7//9/gAM+4AMe4AEP+IAHHOABHuAADnAA",
"98MA//vfwB37gB/74j+9//Ac+4AEf8IAH",
"5+O//HuABHuAP/uf/AA/wAA7wAP/4/+cf",
"7//9/gAc4gAM+4AEP8IAHeMABHOABDnAA",
"0+ME//ufwDn7gB37AB3zgB27gDu5//Icf",
"1/////A/+4A/44A/+4A/+4A/+4A/+4A/4",
"7/v///wc4gAMe4AEP8IAPeMABHOAADnAA",
"1/////w/+4A/+4A/+4A/+4A/+4A/+4A/+",
"7//9//wc44AEe8AAP8IAHfMABDuAAB3AA",
"64AEf+IAHfOAP/vN//3fwB37gB/9//oMf",
"2/OA///f4Dz/wgAd4gAc84AMPcOB//v//",
"4AAM44AM/8IM/nMM4jOM4/////w84gAMw",
"3/OA//vd4AAd44Ac+4AN8gA/wD/9//scP",
"7//9//wc44AMe8AAP8IAHeMABHuAADnAA",
"0+ME//ufwBn7gB37AB3zgB27gDu9//IMf",
"3/ON//vfwAA944Ad+4Af8AP/wj////gcP",
"5/Md//OcBHuAP/ud8zgf4AA/4g/d//8MP",
"0+MF//ufwB37gB37gB37gB37gDu9//IMf",
"4gAM8wAM+8IM7uMM5nOM4////gAM4gAM4",
"9+MN//v/gB37gD+7//s9/+Ac+4AEf8IAH",
"2+OF//vfwDw7wAAd4gAc44AEf+MD//u//",
"7//9//wc44AMe8AEP8IAHfMABHuAAD3AA",
"7/////wd4gAM+4AEP8AAPeMAHHOABDnAA",
"5/Md//ucBHuAP/id8wgf4gA/4g/d//+MH",
"3/OB///d4gAd44AM+4AN8gD/wj/9//sMP",
"64AEOcIAHOMAf/uN5nvdwB//wDud//AMP",
"2/OE//vdwBw9wAAd4gAc+4AEP+MD//v//",
"5/Md//McDPMA//uf8zg/wAA/wgu9//8cP",
"2/OB///f4Dw/wgA94gAc84AMPfOD//v//",
"4gAM84AM+8IM7uMM5nOM4////gAM4gAM4",
"4gAM8wAM+8AM7uMM5nOM4/v//gAM4gAM4",
"64AMe8IAPfMAf/uf//v/gB37gD+7//Icf",
"5/Md//McBHuAP/ud8zgf4AA/wg/9//8MP",
"4gAM44AM/8IM/nMM4jOM4////gAc4gAM4",
"0+MA//udwDnfwB37gB37gB+9wDud//IMP",
"2+OE//vfwBw/wAAd4gAc44AEf+MD//v//",
"9+ME//udwD//wDud//sd/+AMc4AEOcIAH",
"9+OF///fwB37gD/9//+d/+AM+4AEP+IAH",
"5/Od//ucBHuAP/uN+7gd4gA/4gfd//+MH",
"08ME//OdxDu/gD/7gD/7gDu7wHsd//AMf",
"3/OA///d4gAd44Ac+4AN+gA/wj/9//scP",
"0+ME//ufwD37gB37gB37gB37gDu9//Icf",
"7//9//wc44AMe8AEP8IAHeMABHuAAD3AA",
"2+OE//vdwB0dwAAd4gAc+4AEP+MD//v//",
"08MA//OdxDufgD37gB37gD+7wDud//IMf",
"5+Od//ucBHuAf/vf+7w/wAA/wAf///+cP",
"0+MA//vdwB3/gB37gB37gB37wD+d//oMf",
"2/OB////4Dz/wgA94gAd84AMPfMD//v//",
"3/OA///d4gAd44AM+4AN+gA/wj/9//scP",
"64AEf8IAPfOAf/vd///fwB37gD+9//ocf",
"2/OB///f4D//wgA94gAd84AMPfMAH/v//",
"4gAM8wAM+8IM7uMM5nOM4/v///w84gAM4",
"38MN//u/xAA/wwAd8wAf8AA/wH+///Ac/",
"38MN//u/xAA/w4Ad+4Af8AA/wH+///gc/",
"64AEf8IAHfOAf/vd///fwB37gD+9//ocf",
"88MN//u/xHu/5/sd//Of/H//wH+/7/sc/"};
 internal static readonly byte[][] masks=Array.ConvertAll(keys,x=>Convert.FromBase64String(x.Substring(1)));
}
[ThreadStatic]static byte[] nativeInk;
static string[] ReadNative(Bitmap b,BoardLayout l,int contrast=10){
 double unit=l.compactEnglish?Math.Min(b.Width/1920.0,b.Height/1080.0):4.0/3;
 int origin=b.Width/2-(int)Math.Round(960*unit);
 int left=origin+(int)Math.Round(l.columns[0]*unit)-32,top=b.Height/2+(int)Math.Round((l.lineY-540)*unit)-20;
 int w=origin+(int)Math.Round(l.columns[5]*unit)-left+54;
 if(left<0||top<0||w<360||left+w>b.Width||top+40>b.Height)return null;
 var p=SampleRect(b,left,top,w,40,w,40,0,40,1);
 for(int i=0;i<w*40;i++)p[i]=Gray27(p[i]);
 var row=new string[6];var ink=nativeInk??(nativeInk=new byte[24]);
 for(int j=0;j<6;j++){
  int x0=origin+(int)Math.Round(l.columns[j]*unit)-left,rad=l.compactEnglish?(int)Math.Round((j<3?18:35)*unit):j<3?28:49;
  if(x0-rad<0||x0+rad>=w)return null;
  int lo=255,hi=0;
  for(int y=0;y<40;y++)for(int x=x0-rad;x<x0+rad;x++){int c=p[y*w+x];if(c>hi)hi=c;if(c<lo)lo=c;}
  if(hi-lo<55)return null;
  int cut=(lo*(16-contrast)+hi*contrast)/16,first=-1,last=-1,a=-1,t=40,d=-1,num=0,n=0;
  for(int x=x0-rad;x<=x0+rad;x++){
   bool any=false;
   if(x<x0+rad)for(int y=0;y<40;y++)if(p[y*w+x]>cut){
    if(a<0)a=x;any=true;if(y<t)t=y;if(y>d)d=y;
   }
   if(any||a<0)continue;
   int dx=x-a,dy=d-t+1;
   if(dy>=(l.compactEnglish?7:10)){
    if((l.compactEnglish?(dy<8*unit||dy>13*unit||dx<2||dx>11*unit):(dy<13||dy>18||dx<4||dx>15))||Math.Abs(t+d-40)>16||n>=(j<3?3:6))return null;
    if(first<0)first=a;last=x;
    Array.Clear(ink,0,24);
    for(int yy=0;yy<16;yy++)for(int xx=0;xx<12;xx++){
     int bit=yy*12+xx;
     if(p[(t+(yy*2+1)*dy/32)*w+a+(xx*2+1)*dx/24]>cut)ink[bit>>3]|=(byte)(1<<(bit&7));
    }
    int best=193,second=193,digit=-1;
    var keys=l.compactEnglish?CompactFace.keys:NativeFace.keys;var masks=l.compactEnglish?CompactFace.masks:NativeFace.masks;
    for(int h=0;h<keys.Length;h++){
     int cur=keys[h][0]-'0',dist=0;
     var mask=masks[h];
     for(int k=0;k<24;k++){int bits=ink[k]^mask[k];while(bits!=0){bits&=bits-1;dist++;}}
     if(dist<best){if(cur!=digit)second=best;best=dist;digit=cur;}else if(cur!=digit&&dist<second)second=dist;
    }
    if(best>(l.compactEnglish?40:24)||second-best<(l.compactEnglish?6:9)||n>0&&num==0||hi<178&&digit!=0)return null;
    num=num*10+digit;n++;
   }
   a=-1;t=40;d=-1;
  }
  if(n==0||Math.Abs(first+last-2*x0)>12)return null;
  row[j]=num.ToString();
 }
 return row;
}


static string[] HeaderNumbers(Bitmap b,BoardLayout l){
 if(l.compactEnglish){
  var primary=ReadNative(b,l);if(primary!=null)return primary;
  // Compression changes stroke weight. Require agreement before accepting a retry.
  string[] candidate=null;int votes=0;
  foreach(int contrast in new[]{9,11,8,12}){
   var test=ReadNative(b,l,contrast);if(test==null)continue;
   if(candidate!=null&&!candidate.SequenceEqual(test))return null;
   candidate=test;votes++;
  }
  return votes>=2?candidate:null;
 }
 if(b.Width==2560&&b.Height==1440){var v=ReadNative(b,l);if(v!=null)return v;}
 metricSum=metricCount=metricMax=0;var row=new string[6];int retries=0;
 for(int j=0;j<6;j++){
  int w=j<3?44:80;
  var p=Patch(b,l.columns[j]-w/2,l.lineY-24,w,48,w,48);
  int sum=metricSum,count=metricCount,worst=metricMax;
  row[j]=SoftCell(p,w,j,b.Height!=1080);
  // A compressed header may move a column center by a pixel or two.
  // Retry only one incomplete column and reject competing readings.
  if(row[j]==null&&j>=3&&b.Height>=1080&&retries++==0){
   int savedSum=0,savedCount=0,savedMax=0;
   for(int n=0;n<4;n++){
    int dx=(n/2+1)*(n%2==0?1:-1);
    metricSum=metricCount=metricMax=0;
    var value=SoftCell(Patch(b,l.columns[j]-w/2+dx,l.lineY-24,w,48,w,48),w,j,b.Height!=1080);
    if(value==null||metricMax>850||metricSum>500*metricCount)continue;
    if(row[j]!=null&&row[j]!=value)return null;
    row[j]=value;savedSum=metricSum;savedCount=metricCount;savedMax=metricMax;
   }
   metricSum=sum+savedSum;metricCount=count+savedCount;metricMax=Math.Max(worst,savedMax);
  }
  if(row[j]==null)return null;
 }
 return metricMax<=1050&&metricSum<=620*metricCount?row:null;
}
[ThreadStatic]static int metricSum,metricCount,metricMax;
static string SoftCell(int[] p,int w,int col,bool resampled){
 int peak=0,floor=255;
 for(int i=0;i<48*w;i++){int v=Gray27(p[i]);p[i]=v;if(v>peak)peak=v;if(v<floor)floor=v;}
 if(peak-floor<38)return null;
 var runs=lineRuns??(lineRuns=new int[48]);int cut=(peak+floor)/2;
 for(int y=0;y<48;y++){
 int k=y*w,n=0;for(int x=0;x<w;x++)if(p[k+x]>cut)n++;
 if((y<11||y>=37)&&n>w*.7){n=0;for(int x=0;x<w;x++)p[k+x]=floor;}
 runs[y]=n;}
 int best=-1,top=0,sum=0;
 for(int i=1;i<=14;i++)sum+=runs[i];
 for(int i=1;i<=33;i++){
 if(sum>best){top=i;best=sum;}
 sum+=runs[i+14]-runs[i];}
 int left=w,right=-1,t=48,b=-1;
 for(int y=top-1;y<=top+14;y++)for(int x=0;x<w;x++)if(p[y*w+x]>cut){
 if(x<left)left=x;if(x>right)right=x;if(y<t)t=y;if(y>b)b=y;}
 int width=right-left+1,numbers=width<14?1:width<26?2:width<37?3:width<52?4:width<63?5:6;
 if(width<3||width>75||b-t<8||col<3&&numbers>3||Math.Abs(left+right-w)>10)return null;
 int number=0;
 var ink=ink28??(ink28=new byte[140]);
 double gain=15.0/(peak-floor),baseLine=floor+.36*(peak-floor);
 for(int k=0;k<numbers;k++){
 double center=w*.5+.2+10.65*(k-(numbers-1)*.5+(numbers>=4?(k>=numbers-3?.24:-.24):0));
 double cx=0,cy=0,total=0;
 for(int x=(int)Math.Floor(center-4.7+.5);x<=center+4.7;x++)for(int y=t;y<=b;y++){
 double v=p[y*w+x]-baseLine;if(v<=0)continue;
 cx+=v*x;cy+=v*y;total+=v;}
 if(total<120)return null;
 cx=cx/total-4.5;cy=cy/total-6.5;
 int ix=(int)Math.Floor(cx),iy=(int)Math.Floor(cy);
 if(ix<0||ix+10>=w||iy<0||iy+14>=48)return null;
 double u=cx-ix,vv=cy-iy;
 for(int y=0,d=0;y<14;y++)for(int x=0;x<10;x++){
 int i=(iy+y)*w+ix+x;
 double intensity=(p[i]*(1-u)+p[i+1]*u)*(1-vv)+(p[i+w]*(1-u)+p[i+w+1]*u)*vv;
 ink[d++]=(byte)Math.Max(0,Math.Min(15,(int)((intensity-floor)*gain+.5)));}
 int win=1600,next=1800,digit=-1;
 for(int j=0;j<ScoreFont.patterns.Length;j++){
 var pattern=ScoreFont.patterns[j];int dist=0;
 int value=ScoreFont.source[j][0]-'0';
 int limit=value==digit?win:next;
 for(int i=0;i<140&&dist<limit;i++){int delta=ink[i]-pattern[i];dist+=delta*delta;}
 if(dist<win){if(value!=digit)next=win;digit=value;win=dist;}
 else if(value!=digit&&dist<next)next=dist;
 }
 if(digit<0||numbers==1&&peak<181&&digit!=0||next-win<85||resampled&&digit==8&&next-win<220||digit==0&&k==0&&numbers>1)return null;
 metricSum+=win;metricCount++;metricMax=Math.Max(win,metricMax);number=number*10+digit;
 }
 return number.ToString();
}

static BoardLayout Locate(Bitmap b,bool readPlace=true){
 double scale=Math.Min(b.Width/1920.0,b.Height/1080.0);
 bool checkFirst=Pale(b.GetPixel(b.Width/2+(int)(391*scale),b.Height/2-(int)(359*scale)))||
  (Pale(b.GetPixel(b.Width/2-(int)(320*scale),b.Height/2-(int)(377*scale)))&&!Pale(b.GetPixel(b.Width/2-(int)(320*scale),b.Height/2-(int)(354*scale))));
 var aligned=checkFirst?HeaderLayout(b,readPlace):null;
 if(aligned!=null&&(aligned.centered||aligned.compactEnglish))return aligned;
 var fast=FastLayout(b);
 if(fast!=null)return fast;
 if(!checkFirst)aligned=HeaderLayout(b,readPlace);
 if(aligned!=null)return aligned;
 var other=Panel(b,readPlace);
 if(other!=null)return other;
 int w=b.Width,h=b.Height;
 for(int y=h*12/100;y<h*27/100;y+=Math.Max(2,h/160)){
 int mid=w*35/100;
 if(!Header(b.GetPixel(mid,y))||!Header(b.GetPixel(mid+w/24,y)))continue;
 int left=mid,right=mid;
 while(left>0&&Header(b.GetPixel(left-1,y)))left--;
 if(mid-left<w/14||left<w/16)continue;
 int top=y;while(top>0&&Header(b.GetPixel(mid,top-1)))top--;
 int bottom=y;while(bottom<h-1&&Header(b.GetPixel(mid,bottom+1)))bottom++;
 if(bottom-top<h/57||bottom-top>h/20)continue;
 int edge=bottom-2;
 for(int i=mid;i<w*74/100;i+=2){if(Header(b.GetPixel(i,edge)))right=i;else if(i-right>w/30)break;}
 double z=(right+1-left)/768.0;
 double hud=Math.Min(w/1920.0,h/1080.0);
 if(Math.Abs(z/hud-1.20)<0.035){z=(right+1-left)/864.0;left=right+1-(int)Math.Round(768*z);}
 if(z<0.4||z*768<w*.27||z*768>w*.59||left+1195*z>=w||top+370*z>=h)continue;
 // New layout has a dark voice column at the right edge and a separate hero panel.
 var levels=new int[5]; int voice=0;
 for(int j=0;j<5;j++){
 int yy=top+(int)Math.Round(z*(60+62*j));var samples=new System.Collections.Generic.List<int>();
 for(int k=305;k<726;k+=7){var p=b.GetPixel(left+(int)(z*k),yy);if(p.G>p.R+34&&p.B>p.R+25)samples.Add(p.G+p.B);}
 if(samples.Count<24)break;samples.Sort();levels[j]=samples[samples.Count/2];
 var v=b.GetPixel(left+(int)(z*739),yy);if(v.G+v.B<levels[j]*.72)voice++;}
 if(voice<2||levels.Min()==0||levels.Max()-levels.OrderByDescending(t=>t).Skip(1).First()<18)continue;
 return new BoardLayout{x=left,y=top,z=z,row=Array.IndexOf(levels,levels.Max())};
 }return null;}
static string[] ScaledRow(Bitmap b,BoardLayout l,System.Drawing.Drawing2D.InterpolationMode kind){
 const double unit=16.0/15;
 double factor=l.z/unit;
 int y=40+62*l.row;
 int left=(int)Math.Round(l.x+300*l.z),top=(int)Math.Round(l.y+y*l.z);
 int w=(int)Math.Round(480*factor),h=(int)Math.Round(44*factor);
 if(left<0||top<0||left+w>b.Width||top+h>b.Height||h<10)return null;
 using(var tile=b.Clone(new Rectangle(left,top,w,h),System.Drawing.Imaging.PixelFormat.Format32bppArgb))
 using(var scaled=new Bitmap(480,44)){
 using(var g=Graphics.FromImage(scaled)){
 g.InterpolationMode=kind;
 g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
 g.DrawImage(tile,new Rectangle(0,0,480,44),new Rectangle(0,0,w,h),GraphicsUnit.Pixel);}
 return VoteRow(scaled,new BoardLayout{x=-320,y=-(int)Math.Round(40*unit),z=unit,row=0});
 }}
static string[] NewBoard(Bitmap b,BoardLayout l){
 if(l.row<0)return null;
 if(l.variant==3&&l.columns==null&&b.Height>=900){
  double unit=Math.Min(b.Width/1920.0,b.Height/1080.0);
  int right=963+(int)Math.Round((l.edge-b.Width/2)/unit);
  l.columns=new[]{right-688,right-633,right-578,right-491,right-390,right-291};
  l.lineY=540+(int)Math.Round((l.first+l.row*l.step-b.Height/2)/unit);
 }
 if(l.columns!=null)return HeaderNumbers(b,l);
 if(l.variant>0){
  // The voice bar and optional economy columns move all six numeric columns.
  // Use the right edge and team row height measured on this frame.
  string[] prior=null;
  foreach(int off in new[]{0,-1,1,-2,2}){
   var cells=ReadCells(b,new BoardLayout{row=l.row,variant=l.variant,edge=l.edge+off,first=l.first,step=l.step,z=l.z});
   if(cells==null)continue;
   if(prior!=null&&prior.SequenceEqual(cells))return cells;
   prior=cells;
  }
  return null;
 }
 // Keep the trained digit scale. Only resample the player's row.
 double factor=l.z*15/16;
 if(factor>1.04&&Math.Abs(factor-4.0/3)>0.025){
  var normal=ScaledRow(b,l,System.Drawing.Drawing2D.InterpolationMode.Bilinear);
  if(normal!=null)return normal;
 }
 var native=VoteRow(b,l);
 if(native!=null||factor>=0.8)return native;
 var retry=ScaledRow(b,l,System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic);
 if(retry!=null)return retry;
 // A low resolution crop may have clipped the top of a glyph.
 var upper=new BoardLayout{x=l.x,y=l.y-2,row=l.row,z=l.z};
 var center=ReadCells(b,upper);
 if(center==null)return null;
 foreach(int dx in new[]{-1,1}){
  upper.x=l.x+dx;var check=ReadCells(b,upper);
  if(check!=null&&check.SequenceEqual(center))return center;
 }
 return null;
}
static string[] VoteRow(Bitmap b,BoardLayout l){
 var reads=new List<string[]>();
 int bias=b.Height>=1360?-1:0;
 foreach(var shift in new[]{new Point(bias,bias),new Point(bias+1,bias),new Point(bias-1,bias),new Point(bias,bias+1),new Point(bias+3,bias)}){
 var layout=new BoardLayout{x=l.x+shift.X,y=l.y+shift.Y,row=l.row,z=l.z};
 var v=ReadCells(b,layout);if(v==null)continue;
 reads.Add(v);
 if(reads.Count==2&&reads[0].SequenceEqual(v)||reads.Count>=3&&reads.Count(r=>r.SequenceEqual(v))>=3)return v;
 }
 if(reads.Count==0)return null;
 if(reads.Count==1)return reads[0];
 // A disputed column needs a unique winner. Never invent a row out of unrelated cells.
 var row=new string[6];
 for(int i=0;i<6;i++){
  var votes=reads.GroupBy(r=>r[i]).OrderByDescending(g=>g.Count()).ToArray();
  if(votes.Length>1&&votes[0].Count()==votes[1].Count())return null;
  row[i]=votes[0].Key;
 }
 return reads.Any(r=>r.SequenceEqual(row))?row:null;
}
static readonly int[] compactCols={171,152,133,102,67,32},standardCols={217,193,169,130,85,41},stadiumCols={306,282,258,219,174,130};
// Stat cells are consumed immediately. Reuse pixel scratch instead of allocating GDI bitmaps per digit group.
static int[] StatPixels(Bitmap b,BoardLayout l,int i,int width,int center){
 if(l.variant==0){
  double x=l.x+(center-width/2)*l.z,y=l.y+(48+l.row*62)*l.z;
  int left=(int)Math.Floor(x),top=(int)Math.Floor(y);
  int w=(int)Math.Ceiling(width*l.z)+2,h=(int)Math.Ceiling(24*l.z)+2;
  if(l.z<1||left<0||top<0||left+w>b.Width||top+h>b.Height){
   using(var c=l.Slice(b,center-width/2,48+l.row*62,width,24,width,24))return Pixels(c);
  }
  var src=SampleRect(b,left,top,w,h,w,h,0,h,1);
  var output=cellOutput??(cellOutput=new int[78*24]);
  int ox=(int)Math.Round((x-left+(l.z-1)/2)*65536),oy=(int)Math.Round((y-top+(l.z-1)/2)*65536);
  int step=(int)Math.Round(l.z*65536);
  for(int r=0,n=0;r<24;r++,oy+=step){
   int sy=(oy>>16)*w,v=(oy>>8)&255;
   for(int k=0,t=ox;k<width;k++,t+=step){
    int p=sy+(t>>16),u=(t>>8)&255;
    output[n++]=Mix(Mix(src[p],src[p+1],u),Mix(src[p+w],src[p+w+1],u),v);
   }
  }
  return output;
 }
 var cols=l.variant==6?compactCols:l.variant==3?stadiumCols:standardCols;
 double unit=l.z*160/76;
 double scale=l.variant==6?.375:.475;
 int sw=(int)Math.Round(width*scale*unit),sh=(int)Math.Round(24*scale*unit);
 int sx=l.edge-(int)Math.Round(cols[i]*unit)-sw/2,sy0=l.first+l.row*l.step-sh/2;
 if(sw<2||sh<2||sx<0||sy0<0||sx+sw>b.Width||sy0+sh>b.Height)return null;
 return SampleRect(b,sx,sy0,sw,sh,width,24,0,24,1);
}
[ThreadStatic]static int[] cellOutput;
[ThreadStatic]static bool[,] cellMask;
static readonly int[] legacyCenters={346,394,441,517,603,689};
static string[] ReadCells(Bitmap b,BoardLayout l){

 var res=new string[6];
 for(int i=0;i<6;i++){
 int W=i<3?42:78;
 int[] px=StatPixels(b,l,i,W,legacyCenters[i]);if(px==null)return null;int maximum=0;for(int yy=4;yy<20;yy++)for(int xx=1;xx<W-1;xx++)maximum=Math.Max(maximum,(px[yy*W+xx]>>16)&255);
 if(maximum<112)return null;
 int cutoff=maximum>205?146:108;
 var a=cellMask??(cellMask=new bool[78,24]);Array.Clear(a,0,W*24);int left=-1,t=24,bot=0;string digits="";
 for(int x=0;x<=W;x++){
 bool any=false;
 if(x<W)for(int y=0;y<24;y++){int p=px[y*W+x];if(((p>>16)&255)>=cutoff&&((p>>8)&255)>118){any=true;a[x,y]=true;t=Math.Min(t,y);bot=Math.Max(bot,y+1);}}
 if(any&&left<0)left=x;
 if(!any&&left>=0){
 if(bot-t>=7){
 int count=Math.Max(1,(int)Math.Round((x-left)/9.4));
 for(int k=0;k<count;k++){
 if(maximum<=205&&x-left>=5&&count==1){digits+="0";continue;}
 var glyph=Shape(a,left+(x-left)*k/count,t,left+(x-left)*(k+1)/count,bot,10,14);
 char digit=BoardDigit(glyph);if(digit=='?')return null;digits+=digit;}}
 left=-1;t=24;bot=0;}}
 if(digits.Length==0||digits.Length>(i<3?3:6)||digits.Length>1&&digits[0]=='0')return null;res[i]=digits;}
 return res;}

// Only reuse labels from this match. A change of text, an empty result or a timeout forces fresh OCR.
// Scores and result confirmation never use this cache.

sealed class LocalArt{
 public string folder;
 public readonly Dictionary<string,string> urls=new Dictionary<string,string>();
 public readonly Dictionary<string,int[]> vectors=new Dictionary<string,int[]>();
 public LocalArt(){
 try{
  string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"FryDeck","game-assets");
  var pointer=LoadData<Dictionary<string,object>>(Path.Combine(path,"active.json"));
  object id;if(!pointer.TryGetValue("contentId",out id)||!System.Text.RegularExpressions.Regex.IsMatch(id.ToString(),"^[a-f0-9]{64}$"))return;
  folder=Path.Combine(path,"versions",id.ToString());if(!Directory.Exists(folder)){folder=null;return;}
  foreach(string kind in new[]{"heroes-scoreboard","maps"}){
   string dir=Path.Combine(folder,kind);if(!Directory.Exists(dir))continue;
   foreach(string f in Directory.GetFiles(dir,"*.*",SearchOption.AllDirectories)){
    string rel=f.Substring(folder.Length+1).Replace('\\','/');
    if(!System.Text.RegularExpressions.Regex.IsMatch(rel,@"^[a-z-]+/[a-z-]+/[a-z0-9-]+\.(png|jpg)$"))continue;
    string label=FindName(Path.GetFileNameWithoutExtension(f),kind=="maps"?Maps:Heroes);
    if(label=="")continue;
    urls[label]="https://art.watchlog.local/"+rel;
   }
  }
 }catch{folder=null;urls.Clear();}
 }
 public void Build(){
  if(folder==null)return;
  foreach(var item in urls){
   if(!item.Value.Contains("/heroes-scoreboard/"))continue;
   try{
    using(var src=new Bitmap(Path.Combine(folder,new Uri(item.Value).AbsolutePath.TrimStart('/'))))
    using(var tile=new Bitmap(20,20)){
     using(var g=Graphics.FromImage(tile)){
      g.Clear(Color.FromArgb(34,40,55));
      g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
      g.DrawImage(src,new Rectangle(0,0,20,20));}
     vectors[item.Key]=Pixels(tile).Take(400).ToArray();}
   }catch{}
  }
 }
 public string Identify(Bitmap frame,BoardLayout layout){
  if(vectors.Count<2)return "";
  using(var face=new Bitmap(20,20)){
   using(var g=Graphics.FromImage(face)){
    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
    g.DrawImage(frame,new Rectangle(0,0,20,20),new RectangleF((float)(layout.x+798*layout.z),layout.y,(float)(160*layout.z),(float)(160*layout.z)),GraphicsUnit.Pixel);}
   int[] p=Pixels(face);int first=int.MaxValue,second=int.MaxValue;string name="";
   foreach(var item in vectors){
    int score=0;
    for(int i=0;i<400&&score<second;i++){
     int x=p[i],y=item.Value[i];
     score+=Math.Abs((x&255)-(y&255))+Math.Abs(((x>>8)&255)-((y>>8)&255))+Math.Abs(((x>>16)&255)-((y>>16)&255));}
    if(score<first){second=first;first=score;name=item.Key;}
    else if(score<second)second=score;
   }
   return first<1200*22&&second-first>1200*6?name:"";
  }
 }
}
static readonly Lazy<LocalArt> localArt=new Lazy<LocalArt>(()=>new LocalArt());
static readonly Lazy<Task> templateJob=new Lazy<Task>(()=>Task.Run(()=>localArt.Value.Build()));
DateTime blackSince;
bool blackHint;
string captureNote="尚未识别到记分板";
static bool BlackFrame(Bitmap b){
 int w=b.Width,h=b.Height;
 for(int j=1;j<=8;j++)for(int i=1;i<=12;i++){
  var p=b.GetPixel(w*i/13,h*j/9);if(p.R>12||p.G>12||p.B>12)return false;}
 return true;}



sealed class LabelSample{
 int confirmations;
 byte[] saved,work;
 int count,ink;
 int[] bright;
 string text="";
 DateTime when;
 public string Match(Bitmap image){
  int size=image.Width*image.Height;
  if(work==null||work.Length!=size)work=new byte[size];
  var px=Pixels(image);ink=0;int changes=0;
  bool compare=confirmations>=2&&saved!=null&&saved.Length==size&&text.Length>0&&(DateTime.UtcNow-when).TotalSeconds<12;
  for(int i=0;i<size;i++){
   int p=px[i];
   byte v=(byte)((p&255)>153&&((p>>8)&255)>153&&((p>>16)&255)>153?1:0);
   ink+=v;work[i]=v;if(compare)changes+=saved[i]^v;}
  if(!compare||ink<=75)return "";
  int width=image.Width,limit=Math.Min(count,ink)*(width==448?26:12)/100;
  if(changes<=limit)return text;
  // Check a small shift of the same glyphs, without masking any characters.
  if(Math.Abs(count-ink)>limit||bright==null||ink>size/3)return "";
  int target=(count+ink-limit+1)/2;
  for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++){
   if(x==0&&y==0)continue;
   int delta=y*width+x,matched=0;
   for(int k=0;k<count&&matched+count-k>=target;k++){
    int j=bright[k]+delta;
    if(j>=0&&j<size&&work[j]!=0&&j/width==bright[k]/width+y)matched++;
   }
   if(matched>=target)return text;
  }
  return "";
 }
 public void Accept(string value){
  confirmations=value==text?confirmations+1:1;text=value;if(value.Length==0)return;
  var tmp=saved;saved=work;work=tmp;count=ink;when=DateTime.UtcNow;
  if(confirmations>=2&&count<saved.Length/3){
   if(bright==null||bright.Length<count)bright=new int[count+128];
   for(int i=0,k=0;i<saved.Length;i++)if(saved[i]!=0)bright[k++]=i;
  }else bright=null;
 }
}
sealed class MatchLabels{
 public readonly LabelSample Hero=new LabelSample(),Map=new LabelSample();
 public bool PortraitOnly;
}
MatchLabels liveLabels=new MatchLabels();

Task nameWorker;
string[] labelResult;
int heroVotes,mapVotes;
string heroVote="",mapVote="";
DateTime lastTitleBoundary,lastGoodMap,fallbackEnd;
void RequestLabels(Bitmap b,BoardLayout l,MatchLabels memo,int gen,int serial){
 if(nameWorker!=null&&!nameWorker.IsCompleted)return;
 Rectangle area=new Rectangle(0,0,b.Width,b.Height);
 if(l!=null){
  int left=Math.Max(0,l.x+(int)(790*l.z)-3),top=Math.Max(0,l.y-(int)(137*l.z)-3);
  int right=Math.Min(b.Width,l.x+(int)(1352*l.z)+4),bottom=Math.Min(b.Height,l.y+(int)(233*l.z)+4);
  area=Rectangle.FromLTRB(left,top,right,bottom);
  l=new BoardLayout{x=l.x-left,y=l.y-top,z=l.z,row=l.row,variant=l.variant,place=l.place,kind=l.kind};
 }
 string expectedHero=hero;var copy=b.Clone(area,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 nameWorker=Task.Run(async delegate{
  try{using(copy){
   var names=l==null?await Names(copy):await NewNames(copy,l,memo,expectedHero);
   if(session==gen&&matchSerial==serial&&!shutting)BeginInvoke(new Action(()=>{
    if(session!=gen||matchSerial!=serial||paused||shutting)return;
    labelResult=names;ApplyReadyLabels();
   }));
  }}catch{}
 });
}
void ClearVotes(){
 heroVotes=mapVotes=0;heroVote=mapVote="";fallbackEnd=lastGoodMap=DateTime.MinValue;
 System.Threading.Interlocked.Exchange(ref labelResult,null);
}
void Labels(string[] pair,DateTime now,IntPtr hwnd){
 if(pair==null)return;
 string place=pair[1],who=pair[0];
 if(place!=""){
  mapVotes=mapVote==place?mapVotes+1:1;mapVote=place;
  if((mapVotes>=2||map=="")&&(!playing||map==""||map==place||queue.StartsWith("角斗领域")||mapVotes>=3&&(now-lastGoodMap).TotalSeconds>=5)){
   if(playing&&map!=""&&map!=place&&!queue.StartsWith("角斗领域")){

    if(pending>0)Commit(now);else Abandon();
    BeginGame(hwnd,now);
   }
   map=place;lastGoodMap=now;string obj=MapRule(map);
   if(obj!=""&&(queue=="竞技"||queue=="快速"||queue=="人机"||queue.StartsWith("角斗领域")))rule=obj;
  }
 }
 if(who!=""){
  heroVotes=heroVote==who?heroVotes+1:1;heroVote=who;if(who!=hero){learnName="";prospective=null;}
  if(heroVotes>=2||hero==""||pair.Length>=3&&pair[2]=="portrait"){
   heroBoardTime=now;hero=who;learnName=heroVotes>=2?who:"";learnUntil=now.AddSeconds(5);prospective=null;
  }
 }
}


static async Task<string[]> NewNames(Bitmap b,BoardLayout l,MatchLabels cache=null,string current=""){
 string name,place;
 if(l.variant>0&&templateJob.Value.Status==TaskStatus.RanToCompletion){
  name=localArt.Value.Identify(b,l);
  if(name!=""&&l.place!="")return new[]{name,l.place};
  if(name!="")l.label=name;
 }
 using(var c=l.Slice(b,812,176,390,53,390,53)){
  name=l.label!=""?l.label:cache==null?"":cache.Hero.Match(c);
  if(name==""){
   using(var clean=CleanText(c,0))name=FindName(await ReadDigits(clean),Heroes);
   if(name=="")using(var original=l.Slice(b,812,176,390,53,390,53,true)){
    using(var high=CleanText(original,0))name=FindName(await ReadDigits(high),Heroes);
    if(name=="")name=FindName(await ReadDigits(original),Heroes);
   }
   if(name=="")using(var large=new Bitmap(c,780,106))using(var flat=CleanText(large,0))name=FindName(await ReadDigits(flat),Heroes);
   bool portraitOnly=name=="";
   if(portraitOnly&&templateJob.Value.Status==TaskStatus.RanToCompletion){
    name=localArt.Value.Identify(b,l);
   }
   if(cache!=null){cache.PortraitOnly=portraitOnly;cache.Hero.Accept(name);}
   if(portraitOnly)current="";
  }}
 using(var c=l.Slice(b,1110,-133,224,52,448,104)){
  place=l.place!=""?l.place:cache==null?"":cache.Map.Match(c);
  if(place==""){
   place=FindName(await ReadDigits(c),Maps);
   if(place=="")using(var original=l.Slice(b,1110,-133,224,52,448,104,true))place=FindName(await ReadDigits(original),Maps);
   if(place=="")using(var alt=l.Slice(b,1145,-129,202,47,202,47,true))place=FindName(await ReadDigits(alt),Maps);
   if(cache!=null)cache.Map.Accept(place);
  }}
 if(l.label==""&&current!=""&&name!=""&&current!=name&&(cache==null||!cache.PortraitOnly)&&templateJob.Value.Status==TaskStatus.RanToCompletion&&localArt.Value.Identify(b,l)==name)
  return new[]{name,place,"portrait"};
 return new[]{name,place};}


static async Task<string[]> SelectHero(Bitmap b){
 string area=FindName(await TextAt(b,123,183,346,52,3,2),Maps);
 if(area=="")return null;
 string hero=FindName(await TextAt(b,1470,30,414,127,0,1),Heroes);
 if(hero=="")return null;return new[]{hero,area};}
static bool StrongHud(Bitmap b){
 int[] rgb=Patch(b,0,849,1920,230,640,76,0,65);int max=0,bright=0,ring=0,contrast=0;
 for(int y=0;y<62;y++){int row=0;
 for(int x=46;x<156;x++){int p=rgb[y*640+x];if(((p>>16)&255)>194&&((p>>8)&255)>194&&(p&255)>194)row++;}
 if(row>40)bright++;max=Math.Max(row,max);}
 if(max<51||bright<2||bright>24)return false;
 for(int y=0;y<65;y++)for(int x=292;x<625;x+=2){
 if(x>350&&x<470)continue;int p=rgb[y*640+x];
 if(((p>>16)&255)>166&&((p>>8)&255)>166&&(p&255)>166){if(x<350)ring++;else contrast++;}}
 return contrast>31&&ring>3;}


bool playing,recordEnabled=true,shutting,closedReady,starting,ending;
DateTime started,lastGame,lastHud,lastNotice,lastRank,lastNames,lastOcr,lastDisk;
bool attempted=false;int hudCount,boardCount,elims=-1;
string hero="",map="",rank="",currentFolder="",lastFolder="",lastRankValue="",rankCandidate="";
Movie movie;
Label recording=new Label(),context=new Label();
Task videoJob=Task.FromResult(0);
static string details=Path.Combine(root,"对局详情.csv");
static string Stamp(DateTime t){return t.ToString("yyyy-MM-dd HH:mm:ss");}

static readonly string libraryFile=Path.Combine(root,"录像目录.json");
static readonly string defaultVideos=Path.Combine(root,"录像");
static string videos=defaultVideos;
static List<string> videoRoots=new List<string>{defaultVideos};
class Libraries{public string active="";public List<string> folders=new List<string>();}
static bool LibraryPath(string p){
 return !string.IsNullOrWhiteSpace(p)&&Path.IsPathRooted(p)&&
  (string.Equals(defaultVideos,p,StringComparison.OrdinalIgnoreCase)||Path.GetFileName(p)=="WatchLog录像");}
static void LoadLocations(){
 try{
  var cfg=LoadData<Libraries>(libraryFile);
  foreach(string f in cfg.folders)if(LibraryPath(f)&&!videoRoots.Contains(f,StringComparer.OrdinalIgnoreCase))videoRoots.Add(f);
  if(LibraryPath(cfg.active)&&videoRoots.Contains(cfg.active))videos=cfg.active;
 }catch{}
}
static string MediaHost(int index){return (index==0?"media":"archive"+index)+".watchlog.local";}
static void MapFolders(CoreWebView2 c){
 for(int i=0;i<videoRoots.Count;i++)if(Directory.Exists(videoRoots[i]))
  c.SetVirtualHostNameToFolderMapping(MediaHost(i),videoRoots[i],CoreWebView2HostResourceAccessKind.Allow);}
static string[] MovieFiles(){
 var all=new List<string>();
 foreach(var dir in videoRoots.ToArray()){
  if(!Directory.Exists(dir))continue;
  try{foreach(string path in Directory.GetDirectories(dir)){
   if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"^\d{8}_\d{6}_\d{3}$"))continue;
   if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)all.AddRange(Directory.GetFiles(path,"*.mp4"));
  }}catch(IOException){}catch(UnauthorizedAccessException){}
 }
 return all.OrderByDescending(x=>Path.GetFileName(Path.GetDirectoryName(x))).ThenByDescending(x=>x).ToArray();}
void ChangeFolder(string dest){
 if(movie!=null||starting||ending)throw new Exception("录像结束后可更改保存位置");
 if(!LibraryPath(dest))throw new Exception("录像目录无效");
 Directory.CreateDirectory(dest);
 string test=Path.Combine(dest,".write-"+Guid.NewGuid().ToString("N"));
 using(var stream=new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))stream.WriteByte(0);
 var next=videoRoots.ToList();
 var existing=next.FirstOrDefault(f=>string.Equals(f,dest,StringComparison.OrdinalIgnoreCase));
 if(existing==null)next.Add(dest);else dest=existing;
 SaveData(libraryFile,new Libraries{active=dest,folders=next});
 videos=dest;videoRoots=next;
 if(ready&&web!=null)MapFolders(web.CoreWebView2);
 Pulse();Scan();Push("toast","新录像将保存到 "+videos);
}
void SelectFolder(bool reset){
 if(reset){ChangeFolder(defaultVideos);return;}
 using(var d=new FolderBrowserDialog{Description=Ui("选择保存位置。将在所选目录下使用 WatchLog录像 文件夹，原录像保留在原处。","選擇儲存位置。舊影片會保留在原處。","Choose a parent folder for new recordings. Existing videos stay in place."),ShowNewFolderButton=true,SelectedPath=Path.GetDirectoryName(videos)}){
 if(d.ShowDialog(this)==DialogResult.OK){
  string p=d.SelectedPath;
  ChangeFolder(LibraryPath(p)?p:Path.Combine(p,"WatchLog录像"));}}
}
static long Space(){try{return new DriveInfo(Path.GetPathRoot(videos)).AvailableFreeSpace;}catch{return 0;}}



Task modeWork,menuTask;int matchSerial;
async Task ReadBoardLabels(Bitmap left,Bitmap right,int generation,int serial){
 try{using(left)using(right){
  string words=await ReadDigits(left)+" "+await ReadDigits(right);
  string q=Category(words),obj=Objective(words);
  if(generation!=session||serial!=matchSerial||shutting)return;
  if(q==""&&obj=="")return;
  BeginInvoke(new Action(()=>{
   if(generation!=session||serial!=matchSerial||shutting||paused)return;
   var value=new[]{q,obj};
   if(busy||!playing){queuedBoardMode=value;return;}
   ApplyMode(value,DateTime.Now,true);
   if(movie!=null)movie.Snapshot(hero,map,queue,rule);
   UpdateContext();Pulse();
  }));
 }}catch{}
}
string[] queuedBoardMode;
string queue="",rule="",lastQueue="",lastRule="",queueHint="",ruleHint="";
DateTime lastReadMode,hintTime,lastHudIcon,heroBoardTime;

// Coordinates at 480x270. Compare glyph strokes, not brightness or the background.
// The separable 2x2 cells and local contrast suppress map art behind semi-transparent titles.
sealed class HeaderMark {
 public string label;public int x,y,w,h;public sbyte[] template;public double scale;
 public HeaderMark(string name,int left,int top,int width,int height,string data){
  label=name;x=left;y=top;w=width;h=height;
  if(data=="")return;
  var bytes=Convert.FromBase64String(data);
  template=new sbyte[bytes.Length];System.Buffer.BlockCopy(bytes,0,template,0,bytes.Length);
  scale=Math.Sqrt(template.Sum(v=>v*v));
 }
 public static int[] DetailMap(Bitmap frame,int x,int y,int w,int h){
  int width=w+12,height=h+12;
  int[] rgb=Patch(frame,(x-6)*4,(y-6)*4,width*4,height*4,width,height);
  int[] shade=new int[width*height],hp=new int[width*height];
  for(int i=0;i<shade.Length;i++){
   int p=rgb[i];shade[i]=Math.Min(p&255,Math.Min((p>>8)&255,(p>>16)&255));}
  for(int j=3;j<height-3;j++)for(int i=3;i<width-3;i++){
   int k=j*width+i;
   int d=shade[k]-(shade[k-3]+shade[k+3]+shade[k-3*width]+shade[k+3*width])/4;
   hp[k]=Math.Max(-70,Math.Min(125,d));}
  return hp;
 }
 public static void Cells(int[] hp,int w,int h,int dx,int dy,sbyte[] result){
  int width=w+12;
  for(int j=0,t=0;j<h;j+=2)for(int i=0;i<w;i+=2){
   int k=(j+dy+6)*width+i+dx+6;
   result[t++]=(sbyte)((hp[k]+hp[k+1]+hp[k+width]+hp[k+width+1])/4);}
  
 }
 public double Fit(sbyte[] cells,double norm){
  if(norm<50)return 0;
  int sum=0;for(int i=0;i<cells.Length;i++)sum+=template[i]*cells[i];
  return sum/(scale*norm);
 }
}




// A mode and an objective are separate facts. Voting, role queue and team size
// are shared by several queues. Only mode-specific evidence gets a queue label.
static readonly HeaderMark[] marks={

new HeaderMark("快速",14,10,120,26,"AQf24Sc65+fiPCnvBfsAAv7jDD3v7ezm6O/w4+AJAO7rJPv2/vX3Jf34/v8C/+vsAvDmyBBq3OX36uIAB/Pu8V8N7+vjXA7k//z/+/7eFH3u4C1XSThARDvq9egCX/zv+t8qU9j9/P0G8+NMOCcaJikkFCMiNET0AO/QQRy629HkQMnI0+wDAe3f6y763PQLAALsF1Tg7fAbRNzz7tdKD9Pp6P7+7Qll3b4ZD8LCIO3SD1Pt/cYOWdgRE+4SIQkPKhzs7gtL1r3a10LYvc/AJhbi7eU0AcDk4OhJ373qWBvh8ebtGQglEgAKIxMr+NUGxftlDt1KIy0zHiMxVhze1zk0zvTPBEnh4uPrUvDs7dhEBfUL4/Qx0iNjJvYA+tzjBgIgAeEUJ/bu3fUN9Uw9+MLBvSgvIMTFzOT02zTtHVcaKiYwWyPbTOXx6OQ9Qz5U+vVFQzfi1fT+7dbxAxEU7fId+hHv1AEFUgMw8eXSIhoXIPLq+v7e+VLj89T7Tu3G++EfJNj34xg8ytrixUAo29Dp/ADnCEoQ4x4i9Pwy/AAwHvL+Au4r3ekAMPQDFQPsC/z0DTfpz+kvG/wAu8s9EuPo5D8TzOrh6ljY2PL2Agf09ejyOQ7O7N4GL+Du9e4K7gHn6A8r2RLvBBfo9AwJDvvN9kcWAPdv7dFNAOLm90ny7fbhF0be6f79+Qb36AoxJhEBChf8MDH23u4A/hDf60Ly4SDo7ir48fv8G9EHYOgJFbw5NetA6vXrDkDW4/XXLSLe8/36/+sXZBMoDM8FBOAMEvpWFO8S+h0DM/zFDiHc2xxOAdXzHv9S7s4r/+ng5iQg4wTsIh/PAjr4J/Tl7AAf+vsH3Nsz4d4/98sk9ND5+PUE9xbzGOjlGh7v7P4n/NYfJO7s2/4Q8PTn6RPz7P3xDvckQfQEMObg4Ro77Pn03O3uBzD1AxYX4+v39v79IAfSy9ntCvbpBvLg+PwdBujpAP307/wbJv7wA+/4FRID5tb6Fx4bIi775/r8EBMFEf/cBRkFEwD8/v8B"),
new HeaderMark("竞技",14,10,120,26,"Av3m3uLczwI/0NTs4fAC/wL87k72+v/h50z+6ff7/fTwHvj5BfT7M/X7/wAAA/Lo+vPz3/xi5Ozw7+T6+fM1RCceND1HISg4RSbmAuzYGUXU4OzC9VPN2eQD/Ob+XffsA+QaRNz8/PsB+PAzLh0jGx4tJyQfNkf79+gCABIg+/LeFBv2EALuAODBOf6/GC8JJSoVJDP7+uoMPtTy+t9LAeLu4v//6ANS58cYA8XGIuDQGVbk9+fIwQwivbvUN9vBwtvu70QzIj8MCzERLR0bJCvy7uctC8bm4es16c7qSRjo+vbpEQ0kDfkLGQst/9T3GVItICQpJRwkMR02TTfb8AwYQf/4w7rRKc692ekA4upG//kQ4PUy2htZIfr7Aurn/gMgAN0TKPv02fENEhH37uzv9u784PENExn58MQECLvoB/MoQer0//H84vQ+Mz5P7Ps6OCji4PQC78n1BQoc6/gbABLrzfcQ6cQBIiEdExkfExXG2OT55b4sKBTtOz4oBC1fBer55xcvw+Tr0TQg1+L19vfzCz4N3xcj+AQh/PYvKvD/7edAC+Hq9OfZF0bd8//q/iU5KwPNI+nFuh861Pr33j8K1/Ta7kzl3/gABgDs+PPpRhjK8+MPKNPyAfsE6Q9B2Nnm5NfeOBDe8ecfTiQry9ffRQ66D1jY6wDp9E3u8fjfEUTf8v0C/APv4w8kHxcBCA0NKynx5ff67AcoKUIuJkM8NOjw/AYF1Qgt4Pbr/DblUf3iCgrjEkjU5O3dJSDj/Pzv++wdWgEmBM0GA9wNFf1WE/IIANzHMxHNCCXQ1On0Cv/f6S4E/QDi4EdL688CAP/mJyDPACsBIPLv9AYb+fgE5tw/2+FF7MYnBcvx+/f77+oOHNTIIAXW2h0u8vbx+xb34+YBABE63Of39fPxFfQYN//3L/Dt6xY29gTx5u/zCTf4AxwX7enxAAH7CScMyt7g5wgOFygE8QQYHAbrAgwM9uEDJAUC++z6EA8L7t8AEBgMER/76/4ADgsNF/vbCRsJEQf4AgL/"),
new HeaderMark("街机",14,10,120,26,"/PfX1GEWxApA4Pjj1OLt9gHq5mMK9eHj5+TS6vv/AgH99esDBv5P9vIAAQEE9vHVHkDQAOvCQS29zOwM8tbRYT7Fujsruu5EO08j6+jK/G3fxOdTSk5RLuPw/v/rxEEQxhE3yNre7P34/t7nZgPe58IJZDIOOxTj7+lZLb4aQzJPJdM3N0IU1eDHGS6/xhpQ2thLL9P3/fbCHln52CYS3gD7AfP18tc4SkVQxRB6+9kvbvfp7GwryOfzEzr59sy6wsbG51w6KkJU9DQaustV9NwEBM/pajlCMDU4TlZxLcj68TYlwNrPNkrwDNwi5dH9/OPEWjK6AzW+0RT5Axvw8O4CU+Dt1FT9vgBX3fIC6u9wEsLE7U7Sz+bi3PTwNG3/9yfN3M3mRHMDv94K3MZAGgdPKD5L+0NAVEHw1LwyL7666VTY0y84yfX+zAcKvL+6DR26x8fH2wD92ek4RQsYHzUl2Oc0Xizd005ix874GOP838tKAtbr0BFWG0TSDkHKyVIW0PDoKzoPMRUnVioHLjJMTP7mxshC4LoaNc7gQdXvLfzmW1omytTrWOPS4vVX49XqA0MZ7U/6NwjL5mXi6gLrIzcRCmop7xJmFBwsL+bSREY2RxO9FgocJCk758wC/f/k9DUeIygJyAEf5+IAIupA29/yYuLFGlDb6wD74da6+Ve/uhcqvdbL5/Dy9SY3+fvu6t07C+z55Pj95AzW5v8H39r66x8I7gYf9vBL0rwtONDWQB/Z9v4G/N/ka/XX1k4H1fb19g3vwEH1vcnzMSgxADT71AAC/A3i0+UT5vrZ7yb45/L91woY1e5M6d/4PfPvBgMC7985PNzm8U7r6QIG8gPv5TL/JQH74Pol0eT78vkEHhMDIyAkMSbe/DXp8gP39TTu5iAD5e0NFuYWD/7w8Bwz4OvtDSHh1Q8yAPXcCDgX+xM4Gx3zCSco5/gAIgX6Cv7c3OEZJBXxBQgAAhvtBhby9/QHFAAL+fEQGBft5/v5EAYTDAkE+QD7KP/h5fLw3gMB9e3vAwwK"),
new HeaderMark("训练靶场",14,10,120,26,"/gLsMAj77xEM7//76S4Q7P7hHSvx8OjaIwTb8uwH9/H+O+cTOtbvFvcGBwTyAP3xFSfp8ikiJxkOJCj3//r0LRTv9Sb68yrz+TLzAuEEOuDhHBwDLhQeIBvw6RokDwohHvUbGx4gFD3z9fLkKQbn/A8B7wI9Ow7u+fHv6gDuBSbhBCTWFxTp6fom0v8Q5vwp6wIMGAv0+OMz6ecw2usvyRzgACHp9+7gLPLs89XbAR720uf/Cw358fXtGQ/XG/rZJPbr9y30/DH+6B4d6ePm5/ML8d/7HQvuzgwS3ivRHAfeASkiKCIA3AcsBcrV5fgHDxc9EO7sKPrwNen2NfLmGBYkNtfYMRHoMAXb9QH0/hDyIgLq5iHhBPvgOe/r/O8lDtn1OC4m9xAeLAny8PpECe4KOPMWLesdMvkA9/op5NQDKOnYJP75BffnIAUAAvwt4iXyLQYXJ+X29+Qr89bs3i0A7DHlPPn09gUV4N0SEtUS+dsR//L48SjjAwQMFQ0dGQowFuTuO/oADBT66iYXBhse7fMI6QMo4unRCCPJKOn8Kd795PLT6PUW19kL5d8C6Oj+D/nvDgTo9dMODOL0+/T09wor7PzcLBPX6+3o9Anz4CMnEf8ARtECKsdAAub68PYB/AcC1wML5fwL6uPj6+jd3+8lJN0r6gkL8AEP7wEk9QT4E/Xs/fP3AwL1FiUPCA491PVE1fI86/z2EDwY9Cns5x4h8iYa/ggNCxcgDP4i5/ks5QIV9QgFABgJBA8IBeT+9f0mAO8iC+Dx9ADSBzvtzTQR5AP9Ew3nFPsZEvfo/CUG9Q4lFATz+w/k/RgHA/oJ8fsF8wv+8eoBBvgH+hEW8QYB9fz59O8AGffsGh7y9gAF/OnwFw0TEBcH7fb5APv/BvL4AQD9BgT5Af3m9vD3/wIF/wQB9wAAEATt/AXt8A30APwB/fL9DfvxAAAA/u4ZCtHk2OUjBPT6/AEFBPb+APkE9vsDCP/1+fj3/AH9Awrp/+z6Cfv7BAb78gL7APn/Avr9+v0AAAAA"),
new HeaderMark("快速",14,10,120,26,"AADr13L16ADdDW7e8gAA///44wDz5efg2THg4ef0AAD47Qz4//XiMPn1AgEAAADg4ebm2dhX6tTn6NT9AQDbBG/b4eTDMSjD5gD/AOAYfeDc8fDPDXDP5PL3/u3UdA/f/+L8e+Xs/v0A/d8LXD0tIDRWICk8RkfyAOfEKhzA79/LYvzJ3/z/AOf2fc4Pa0VAJxVDRHos1ePnc+XoANQoOdPw3OoA7uF99LrzGsu6C/nC6X3n6fH+Ki/WHn1EJEZabdfp/vLwM/nWy8e6U+i8yOvy/9UpJ8Xi5NNND7/HGjLp9+kAGAcTKvr7NBQZF+rwx08MKh9Nz8cNRboQTtT46NTRxdXyWkQpGTtCTdbe+dQ5E87s4dRmveVQXgLoAPzS7NRXALwCUtDy8twA/V7zHOBIwroqFbouE8zoFEAcEcYwGboMI7ribN7u6cZKVFd8F98+Pl0IzOQA88bBHBUU8vYQART4u/cBXwAZLMXT29B10M142NroCSxw/cJyI/4TLP9OKNL73v5kzdnrzBdV9c7Z8//wAEEm5A1B8/M2APYmP+v2585k3QFhTD4ZMkgrYhjI0MZnydQOCFxD8f0l+Ov+1CkyxuXYz138x/H/AADt+xnzIjjb+ewGNecEKev15/we4fTkxCQO8+TdBPcZ6xAECePJCN0n/hq64PHz108b2v/m33bf6AEAAP/0wegZOxr2/gj8MjLvv/oA/vb5/A3XEwv3AuPx9/kh7Q715RM/+uYJ1GY8zOfa2XPZ2+PNI0LW9gDo/uMCcjscJ874JOf5OQNvU9n2+RYO08gRTcEKOMDo8fPV4SLeEh3pxB4UweZY7EDaBDrB0SkEIBvZ9/AT+vMDDcEzBLpGCboTKbrd7v0A32Tvwitg4MfkZynS+e3aJjUl+uoA/EDL9/rmIBMOIP0SSjTmO+nY3Phv9PH1zNkc0z445hQQ7OPs9gABASXKDhPK2Bbg41Mx3vo9B+gUGRILEQwCDBMPysUAECYZ69HeMhwMEEAA7Pr9FwwBPxDHBjAuEf33AAAA"),
new HeaderMark("禁用",207,40,52,16,"/OLk59fn8vDp+uvy8fDr7ej38Ovj8d3y6fPnB2kMEm7myTAiPDAJ5StCHUMw0B4o7DxF9uMxN/Y4QdjkOgsOKv+//hkjAc3pNSM4Kyzn5wH9ABDfyBsVEgci0OAqCAIzxQEawRo5+9PvKh8tIPzDNhMqAyC9GytGFw3gGiziHUHo4SU3JgMy9SoO2hQWDtgvHfdD9tY3OUgvN/btEO4g1fLuH+Pw6DbdDR7dyvco7eLcDvDq9v3n7eLy5vjlAvXx4+715u788eb75u7j5u7z+w=="),
new HeaderMark("被禁",201,37,78,20,"/fMe+N7OFQrG8/LcD+/T4Bfp5/vh8SDR7SDi5fTXCgvN+gYT5Ob/79pIA9f5QSr87u0kWjDgHFku7+1FNWIUJF06QPDRNS3AGB8rH+/19zkuEeo1DRVm978aVS7PKlYuzuj43xTp8QPd7+M5RyEENgkdLwjk7NkEDf7sBAjU0gI78uD+9PcVJNTEAAQhJwfxwtblQ7oiQeEg+t3139k8IPUrAiMy2t/bCAD/+RXr6OHXT9UP8fZKxc8YIRa+DQknEerz71FJFvIi4+8+0OMAGBr5BwgH2+M+SuYgAvJYIdEvEQK+DAUfE9f28vgixRbZEkDOxvchGfspEQ8dBdwA0yJJUQ7Z893gJgsgA/ctAODz7NAy/y/lPFX84N4cPs0l7CNB7drZIlDa1EMZ48ceYCw5FxE6OB/p7+8pLgRN8dxmCfFBzSdW2c8vGNhWTNrazu5GWuP0+9XfMxTcDQj1/vHz69rv4t3q9+/h6+/o9ezm7f7y2eT9B+Pe7frx3+3h9OLf4+wB"),
new HeaderMark("军械库",45,10,58,16,"6x4g/RghGhr83fU349fX9C8A8ujy+OcwDewA+v4xK+05DOgEaRzJFDneBfQsRBLO+jwVGDIbHTkG6/L+FinzCBTt2AJFDuYQEjUF+9AtGsco/ugK8fUB2jEg7Av0+tvK/VLLCg4H8x/g3CzzJQcNBAoA9/sQK+kUDg7wzOosGu0sHgskCtoADwAk6SIE8e3+BPXV/hbt//X57AbS4Q/3/iTV6yAC7/MhDvkR9/sAGg8GFQ7tCB/aIRkA5P8NAfz0Ff0F9wv/BwL/AAH/GP0M8t3/ATQZMwHb+vj3AAD1+fr68/b5+f3+AA=="),
new HeaderMark("自定义",15,29,122,22,"/vz7/wD7+vv6/v3+9vj6AAf+9fYB//f7AAD6AAD0/QMAAPsBAPf3/P34+vj3/v/y9vb/APr79v779/39Avz4ChAOEwbwDBMRG/7rDhgaCewPGRIT+wQVFxkZ/BEfGgv3+fgBHRsaD+35GxwRGvT4JQ7s8xcg9PkeJRP5/hIG9xMB+RP9/Q8D+BQD/vX7IPX6GgDx+RUD7PohAPcA/f38FAzyHBLlDhf5ChTv/B4K6fohDusPEfUF+goP9PUW9fkT8/QN9/0W/fHuEQjkAhb17fsa+N4EF/Hv/wP0+hz16xcA7RkB3Q8H6gYSAOgHGvnnHQTp+/8MBfcCCPYKCvEBDvL9D/vy/RT78wsP8u8MEO30EgrwAQD/9Aga8fcH8voY8u0Y/u4SD/jwFw7y8xH6+fv/CAL/APP9Dv/1Bwb4BAP7+f8M+PcO//L9EwHz/QwD+/v+/P0UB/T19PEJEuj5E/fzCwb4AQkJ7AUH+/z9/wYCAP/1AAMAAAT++QcJDQD7Cv77D/30AQ399/8JBhL9/Pz9Dv/9A/v3DQ70Ag71/wX/AgYAB+8EERMB/AEG/gAB/AMCAggA9QAKAv/8AQkFAgP9+QQH/vcDDQAB/QD9AAj8AA8C+wwFAAwG8wwE/QwAAwD4CQX9AgADBfj+Av4IAPsLAPgDBvn3/ggA/Aj//PwJBPz5Agv3+/4E/gMH9/0OAfsM+gAL/fQQ/wUN9wj5AAr89P4BAQH/AgD+Af/+AP/+AQH+/AIE//4B/v4BA/7+AAEB///+/wADAv4AA/r+Bfr8AP39Av///P0C/QIA/wH+/wABAwQA//8AAP///wEB//sAAQAB//7/AwD9/gIDAAD8/v0BAgABAgH7/wL+/gAAAP4A/PkB/wABAAAAAAA="),
new HeaderMark("热身",13,13,86,22,"AP3b+ywS6+EHI8oUDuYo5vAZGAnn2Agi7Nv0IOAIGs/kJx7m5vIg7OEi+/vi/VM+XR66ST/NafMWYL4dXD5oFbtWXdLEWFLCUSDGSUlIRccFeNr9ePT12zY2vj4Ty0DlHC3AMR++OA6/QRTGSjLB7lgD0E3j9VnKEljAJjS8Ikbf8eZA+ddN3eUs50Hc20zl2Enkykbd4z8Rvhg+4uZNyQwswC0UxUf5w0IZ2e/yTvvJ3dMRGBcQwPxD0fwxvwQ4vwov8Ng6IMQWH8I4HcHeyfxD09tK9Oj16yw599DnFyQb4NEXJM0PHt4vFs0SHuoAIxK/MA3GEEAU1s0DMAsbLOTx9u7fHjrv3x8XFd/hJgnSGhsfINDrJfYPCwcA3y/84N8GRwzRDhsGJRjk9/b73+ktAOoX/BTo7yH27BHoDQbRChLzG/sS4gEp3+bv4B4M2zP4xBoK5wACEvP5D+wQCfQU9Pgb5AUb4xUF3hoCBAb1GdwQCfMR8O4j9/Ej7O4n8vUCEBnzDQrtDvzyEfgDC98ZCPEJ8fcOAe/w6w7rDv72IAnuD+YTCOgBDPv+AAAJDg3y/An1+AH3DP34DvoDDfX/B/j29v4CBwEL9QwBCv39Gf/0AAUB+QA="),
new HeaderMark("禁用",207,37,48,14,"/vf44NX75Nng++Ty6fHy+uPQ+eX58PDv489QXwUuF0xUzhnqHEb8TEgrPRRBDFEl2/0ZDTUB/FsovTsUDQIE5hs2BR3uIQ/z2hUp70lUERsLvU1PGBYcSdn5JBgou0HY61gTIfMgRy3GBhYgQMU+OiXYH0HLDU/y5Swx+9X6+x/lCuDwHA30/AI40R8NOP3jANLZ5vfn4OD/5fXjzvHj2uPi68/01dwA"),
new HeaderMark("被禁",185,68,114,22,"AADQ29Lj/sfgz+Pvx/XR5uTHAMf61dXj+8biyuUBAO3QANTj5NHk9sza1c4AyeLV1AHG4+7pz9/G+ccpfXgAujV8dwC+fc4mHwl6um4JA315ulp7dfjR2uh9vh4j13d9Agh9eTu6HX15KbpjfUjCTHtT5MB78BUc2H3LKBsAbMNk9hZfxWu+aBS6CHi6RSvHxhtPum7+F0S9un3mFlLNfcUZR8V80bwhNud92+ppulf7GTS6ZesAVtROuk4pDy7BcsG9Hya6c/vNxEgUwnm6VQy68Xu6LRQVUrpAGBBUusFr8RhAxhslyW+6Pg7Kdro+ETgSulcVFvgMYry9aBPae8DGwXrLE1O6d8O9HSK6fdonG7p6zygZvdN98LrNwxtsefu6ZyREKcpO3l/5/jD4YNL2c3i6csIbSsTN11xtY/vhWn36BkMzRrp35/F1ujt9RboHfffQwXvWE0TZUiJbABQp62XOFhP9a7puBboNbLpBG8XFHTa6b/AXLb69YRp0uup7uhsrzHrB18m6B33L9nK6JRITLLpm3iQU+nO6cOcHN8hzvr0iHLp85s3DVhvHd7pfBLr+c7pZuhs8ulkTFku6zCHEE0XGLCO6felKGuB3unffDjnbeLo5FRVUvcJvAvJ9wMfRe9EbR8h5vb4sLMFvv1IZxX3HPxm6+n26Tx3IWm57Or59xxs55n26TRgbQbp92yV5eLpsdX3v0NISfbpAGQR5fe1jG9Z9uzV5fRi6eX0txW19UMDr39PjxvzI7erLAMb94uDryQDN6OPQ4wHG2dbTAAD9xgDk3vTG5PTf4/7HAdDV4skAzNTr9sbjyvEB"),
new HeaderMark("偏好",196,39,78,16,"Ae/p4e/04+vh7/7/AAD+9ufn6fzr5eHi7+Tz5fLu6ODp8uLl3fD96AIIJQbbDAYzKNnk8Or14xgnC8v+CyoG5Ar1KgD7HyMZ6hD1KhTl7QogWwTbOgM/EuwKBAjaADYx+OkpJyIF9Fb0NN/qMjrr5jAyRRva6icBH97xJBw17AQvJyf4C0sXx/kxNzDeGwAgFdUfMxbgEgASQeXeC08fFxsJDzc46+Dt6N70TBIs5gFGJj3pLhgW2vhCKCTiJEI3NtzbBPQOFgII3fXc+P75//PuBAIM8Pzs3/EH7PUJ6BXzzwj57e788Pr78+bj4err8uny+gAAAf/66uXp+O3n6+fv6e7r9/bo8ez66+nm7P3/AAD8/fz9AAAAAAAAAAIA+gr8/P/+/gIAAP//AAAA/P3+AAAAAAAA"),
new HeaderMark("偏好",193,36,82,14,"ANbO5uDjyN8A5OHj4N7l3uTXz+LmAN7V8NLg3+TV0/TW3tjnAODP4/3bNDDbQP4YBtn5QvsP/PFB/R4x/lXU9UIFPfs3/B8r/j31QQbVLP8HA9swSQzWB3hWzBv4HxY/FeUoGzhG0t1nC8o1BeAbGUTqNR0c980lcjPcA0j1Px/2SRu9WD8DMRE/Kd87umjyyFLo4gkmDv5IFgzNJPvCGuprN8Il4hU1WBkYAcw0zTACBC9f2BcuEtT20DIgyjpOGxvJOMnQWscxGSEiyGpFHuQSQjPKHwfFTBgd1glyJyImxyRN6j//CCpJEuYwDlIQxkw8JPPZ3ejk6tzc5Pf55gDa5+zp2+Pj5+8A7fXl3v3j193jANf08eAA1+Pp6gA="),

};
static double[] HeaderScores(Bitmap frame){
 var results=new double[marks.Length];
 for(int n=0;n<marks.Length;){
  var m=marks[n];int end=n+1;
  while(end<marks.Length&&marks[end].x==m.x&&marks[end].y==m.y&&marks[end].w==m.w&&marks[end].h==m.h)end++;
  var hp=HeaderMark.DetailMap(frame,m.x,m.y,m.w,m.h);
  var cells=new sbyte[m.w*m.h/4];
  for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++){
   HeaderMark.Cells(hp,m.w,m.h,dx,dy,cells);
   int sum=0;for(int i=0;i<cells.Length;i++)sum+=cells[i]*cells[i];
   double norm=Math.Sqrt(sum);
   for(int j=n;j<end;j++)results[j]=Math.Max(results[j],marks[j].Fit(cells,norm));
  }n=end;
 }
 return results;
}

// The compact banned-hero strip can still be visible if we joined mid-game.
// Never infer Quick Play from an absent strip. Only run on a validated scoreboard.
static bool HasBanStrip(Bitmap b){
 var pixels=Patch(b,316,24,332,84,83,21);
 int marker=0,tiles=0;
 for(int j=3;j<18;j++)for(int i=6;i<18;i++){
  int v=pixels[j*83+i],r=(v>>16)&255,g=(v>>8)&255,t=v&255;
  if(r>40&&r-g>28&&r-t>16)marker++;}
 if(marker<12)return false;
 for(int slot=0;slot<4;slot++){
  int red=0,bright=0,lo=255,hi=0;
  for(int y=4;y<=16;y++)for(int x=20+slot*15;x<33+slot*15;x++){
   int v=pixels[y*83+x],r=(v>>16)&255,g=(v>>8)&255,t=v&255;
   if(r>68&&r-g>28&&r-t>14)red++;
   if(g>88&&r>110)bright++;
   lo=Math.Min(g,lo);hi=Math.Max(g,hi);
  }
  if(red>=24&&bright>=5&&hi-lo>67)tiles++;}
 return tiles>=3;}


static bool BanScreen(Bitmap b,bool final){
 // Red voting rails on each side of the heading, or the two red edges of the reveal.
 int[] p=final?Patch(b,0,352,1920,376,120,18):Patch(b,420,125,1080,92,135,23);
 int w=final?120:135,h=final?18:23,band=final?14:43;
 int a=0,c=0;
 for(int j=0;j<h;j++)for(int i=0;i<w;i++){
  if(i>=band&&i<w-band)continue;
  int pixel=p[j*w+i],r=(pixel>>16)&255,g=(pixel>>8)&255;
  if(r>110&&r>g+70&&r>(pixel&255)+40){if(i<band)a++;else c++;}}
 return Math.Min(a,c)>(final?70:6);}
static string[] VisualMode(Bitmap frame){
 var scores=HeaderScores(frame);
 double max=scores.Take(5).Max();int top=Array.IndexOf(scores,max);
 string label=marks[top].label;
 double next=0;
 for(int i=0;i<5;i++)if(marks[i].label!=label)next=Math.Max(next,scores[i]);
 if(max>.34&&max-next>.135)return new[]{label,"",max>.54?"title":"faint"};
 if(((scores[5]>.68||scores[10]>.68)&&BanScreen(frame,false))||(scores[6]>.62&&BanScreen(frame,true))||scores[11]>.75||scores[12]>.73||scores[13]>.74)return new[]{"竞技","","ban"};
 if(scores[7]>.64)return new[]{"角斗领域","","armory"};
 if(scores[8]>.72)return new[]{"自定义","","lobby"};
 if(scores[9]>.73)return new[]{"热身","","title"};
 return null;
}
static string Category(string text){
 string t=Norm(text);
 if(t.Length<3)return "";
 bool quick=Has(t,"休[闲閑閒]比[赛賽]?|休闲模式|快速比[赛賽]?|快速遊戲|快速游戏|快速对战|快速對戰|快速匹配|快速模式|QUICKPLAY|UNRANKED");
 // Never take the RANKED suffix of UNRANKED for a second vote.
 bool ranked=Has(t,"[竞竟競]技比[赛賽]?|[竞競]技模式|竞技对战|竞技开放|竞技职责|竞技预设|排位赛|COMPETITIVE|^RANKED(PLAY|QUEUE|$)");
 bool arcade=Has(t,"街[机機]先锋|街機先鋒|街機遊樂場|街机模式|ARCADE");
 bool custom=Has(t,"自定义比赛|自定義比賽|自定义游戏|自訂遊戲|自定游戏|CUSTOMGAME");
 bool training=Has(t,"训练靶场|訓練靶場|训练模式|练习靶场|PRACTICERANGE|TRAININGRANGE");
 bool bots=Has(t,"对抗电脑|對抗電腦|人机训练|人机对战|PRACTICEVSAI|PLAYVSAI");
 bool stadium=Has(t,"角斗领域|角鬥領域|角斗场模式|STADIUM");
 bool warm=Has(t,"突击模式|突擊模式|SKIRMISH|等待比赛时热身");
 bool tutorial=Has(t,"基础训练|新手教程|新手教学|BASICTRAINING|TUTORIAL");
 int count=(quick?1:0)+(ranked?1:0)+(arcade?1:0)+(custom?1:0)+(training?1:0)+(bots?1:0)+(stadium?1:0)+(warm?1:0)+(tutorial?1:0);
 if(count==0)return "";
 if(count==2&&stadium&&(quick||ranked||training))return training?"训练靶场":quick?"角斗领域 · 快速":"角斗领域 · 竞技";
 if(count!=1)return "";
 return quick?"快速":ranked?"竞技":arcade?"街机":custom?"自定义":training?"训练靶场":bots?"人机":stadium?"角斗领域":warm?"热身":"教程";}
static bool Has(string t,string pattern){return System.Text.RegularExpressions.Regex.IsMatch(t,pattern);}
static string Objective(string text){
 string t=Norm(text);
 if(Has(t,"攻击护送|攻擊護送|混合模式|HYBRID"))return "攻击 / 护送";
 if(Has(t,"运载目标|運載目標|护送|護送|ESCORT|PAYLOAD"))return "护送";
 if(Has(t,"闪点作战|閃點作戰|FLASHPOINT"))return "闪点作战";
 if(Has(t,"机动推进|機動推進|推进机器人|PUSHROBOT|^PUSH$"))return "机动推进";
 if(Has(t,"攻防阵线|攻防陣線|CLASH"))return "攻防阵线";
 if(Has(t,"占领要点|佔領要點|控制要点|CONTROLPOINT|^CONTROL$"))return "占领要点";
 if(Has(t,"团队死斗|團隊死鬥|TEAMDEATHMATCH"))return "团队死斗";
 if(Has(t,"自由死斗|死斗模式|DEATHMATCH"))return "死斗";
 if(Has(t,"夺旗先锋|夺旗模式|CAPTURETHEFLAG"))return "夺旗";
 if(Has(t,"神秘英雄|随机英雄|MYSTERYHEROES"))return "神秘英雄";
 
 if(Has(t,"决斗先锋|淘汰赛|ELIMINATIONMODE"))return "淘汰赛";
 
 return "";}
static string MapRule(string name){
 if(string.IsNullOrEmpty(name))return "";
 string url;
 if(localArt.Value.urls.TryGetValue(name,out url)){
  if(url.Contains("/maps/hybrid/"))return "攻击 / 护送";
  if(url.Contains("/maps/control/"))return "占领要点";
  if(url.Contains("/maps/escort/"))return "护送";
  if(url.Contains("/maps/clash/"))return "攻防阵线";
  if(url.Contains("/maps/flashpoint/"))return "闪点作战";
  if(url.Contains("/maps/push/"))return "机动推进";}
 switch(name){
 case "暴雪世界":case "国王大道":case "好莱坞":case "艾兴瓦尔德":case "努巴尼":case "中城":case "帕拉伊苏":return "攻击 / 护送";
 case "渣客镇":case "多拉多":case "里阿尔托":case "哈瓦那":case "直布罗陀":case "66号公路":case "皇家赛道":case "香巴里寺院":return "护送";
 case "高架车站":case "釜山":case "伊利奥斯":case "漓江塔":case "尼泊尔":case "绿洲城":case "南极半岛":case "萨摩亚":return "占领要点";
 case "拉克瓦广场":case "斗兽场":case "新皇后街":case "埃斯佩兰萨":case "鲁纳塞彼":return "机动推进";
 case "花冈":case "阿努比斯王座":return "攻防阵线";
 case "新渣客城":case "苏拉瓦萨":case "阿特利斯":return "闪点作战";
 }
 return "";}
static string ChooseRule(string objective,string mapName,string category){
 if(category!="快速"&&category!="竞技"&&category!="人机")return objective;
 var byMap=MapRule(mapName);
 return objective==""||objective=="护送"&&byMap=="攻击 / 护送"?byMap:objective;
}
static Bitmap MenuTile(Bitmap b,int x,int y,int w,int h){
 double z=Math.Min(b.Width/1920.0,b.Height/1080.0);
 int left=(int)Math.Round(b.Width/2+(x-960)*z),top=(int)Math.Round(b.Height/2+(y-540)*z);
 int width=(int)Math.Round(w*z),height=(int)Math.Round(h*z);
 if(left<0||top<0||left+width>b.Width||top+height>b.Height||width<2||height<2)return Crop(b,x,y,w,h,w,h);
 if(width==w&&height==h)return b.Clone(new Rectangle(left,top,w,h),System.Drawing.Imaging.PixelFormat.Format32bppArgb);
 return TextTile(b,left,top,width,height,w,h);
}
sealed class ModeRegions:IDisposable{
 public Bitmap title,center,small,bottom,right;
 public bool ban;
 public ModeRegions(Bitmap b,bool hud){
  try{
   title=MenuTile(b,20,8,840,214);
   center=MenuTile(b,650,10,950,236);
   ban=BanScreen(b,false)||BanScreen(b,true);
   if(!hud){
    small=MenuTile(b,24,20,556,134);
    bottom=MenuTile(b,60,710,1000,280);
    right=MenuTile(b,1100,715,800,300);}
  }catch{Dispose();throw;}
 }
 public void Dispose(){foreach(var p in new[]{title,center,small,bottom,right})if(p!=null)p.Dispose();}
}
static async Task<string[]> ReadMenu(ModeRegions parts){
 bool hud=parts.small==null;
 string left=await ReadDigits(parts.title);
 string mid=await ReadDigits(parts.center);
 string q=Category(left),ruleText=Objective(left+" "+mid);
 if(!hud&&q==""){
  using(var clean=CleanText(parts.small,0))q=Category(await ReadDigits(clean));
  if(q==""&&Norm(left).Length<2)using(var alt=CleanText(parts.title,2))q=Category(await ReadDigits(alt));}
 if(q!="")return new[]{q,ruleText,"header"};
 if(Has(Norm(mid),"禁用英雄|被禁英雄|BANHEROES|BANNEDHEROES")&&parts.ban)return new[]{"竞技",ruleText,"ban"};
 if(!hud&&q==""){
  string banner=mid;
  if(Category(mid)=="")banner+=" "+await ReadDigits(parts.bottom)+" "+await ReadDigits(parts.right);
  if(!Has(Norm(banner),"选择模式|選擇模式|所有模式|挑战任务|游戏设置|CHOOSEAGAMEMODE"))q=Category(banner);
 }
 return new[]{q,ruleText,"banner"};}



int queueWeight,hintWeight,modeHits;
string modeCandidate="";
DateTime modeSeen,lastVisual;
static int Weight(string src){
 switch(src){
 case "title":return 6;
 case "board":return 5;
 case "header":return 5;
 case "ban":case "faint":return 4;
 case "armory":case "lobby":return 3;
 default:return 2;}}
void ResetMode(){
 queueWeight=hintWeight=modeHits=0;modeCandidate="";
 modeSeen=lastVisual=hintTime=DateTime.MinValue;}
bool ApplyMode(string[] labels,DateTime now,bool active){
 if(labels==null)return false;
 string q=labels[0],objective=labels[1],src=labels.Length>2?labels[2]:"board";
 if(active&&objective!=""&&(rule==""||objective=="攻击 / 护送"))rule=objective;
 if(q=="")return false;
 if(modeCandidate==q&&(now-modeSeen).TotalSeconds<5)modeHits++;else{modeCandidate=q;modeHits=1;}
 modeSeen=now;
 int weight=Weight(src);
 if((src=="faint"||src=="banner"||src=="lobby")&&modeHits<2)return false;
 bool selection=(src=="title"||src=="faint")&&modeHits>=2;
 if(q=="热身"&&(queue=="自定义"||queueHint=="自定义"&&(now-hintTime).TotalSeconds<65))return selection;
 if(!active){
  if((now-hintTime).TotalSeconds>65||weight>=hintWeight||queueHint==q||selection){
   if(queueHint!=q){ruleHint="";hintWeight=0;}
   queueHint=q;hintTime=now;hintWeight=Math.Max(weight,hintWeight);
   if(objective!="")ruleHint=objective;}
  return selection;}
 if((queue=="训练靶场"&&src=="armory")||(queue=="自定义"&&src=="ban"))return false;
 if(queue.StartsWith("角斗领域")&&(q=="快速"||q=="竞技"))q="角斗领域 · "+q;
 if(queue!=q&&(weight<queueWeight||queue!=""&&modeHits<2&&weight<=queueWeight))return false;
 queue=q;queueWeight=Math.Max(queueWeight,weight);
 return selection;}
void RankedLabel(){
 if(queue=="自定义"||queue=="训练靶场")return;
 queue=queue.StartsWith("角斗领域")?"角斗领域 · 竞技":"竞技";queueWeight=8;}


string hudGuess="";int hudRepeats;
static Dictionary<string,int[]> abilityMasks=new Dictionary<string,int[]>{{"猎空",new int[]{0,0,0,0,0,0,0,0,2046,0,33554430,0,67108862,255,67108862,8388607,67108862,33554431,67096574,33554431,67044350,33554431,66978046,31981567,66846974,29425663,66847742,29376511,67043838,32509951,66846846,33292799,66060350,33489407,66076798,33546751,66847230,33550847,33292542,33547263,32505918,33546399,32505870,33538063,29364238,33538063,8442902,16769031,21013768,16769031,8672312,16766978,4,8380417,0,8380417,0,8380418,0,0,0,0,0,0,2032,0,33292288,0,0,62,0,2080768 }},{"卡西迪",new int[]{-126977,1,-126978,511,-126992,511,-127008,508,1887307712,496,538838912,480,1010698112,480,436078339,448,268306183,448,134088207,448,66979343,16777696,33424927,-486538760,8259103,-83885572,4064782,-16776706,1967872,-1644166657,-1072954368,2113929471,-1072955392,255,-1072955392,255,-1073741824,255,0,0,1572864,0,0,0,0,0,0,0,1,0,1536,0,1065353216,0,0,192,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0}}};

static readonly string learnedPath=Path.Combine(root,"技能特征2.json");
int[] prospective;
DateTime learnUntil;
string learnName="";
static void ReadAbilities(){
 try{foreach(var p in LoadData<Dictionary<string,int[]>>(learnedPath))
  if(heroList.Contains(p.Key)&&p.Value!=null&&p.Value.Length==72)abilityMasks[p.Key]=p.Value;}catch{}
}
void LearnAbility(int[] mask,DateTime now){
 if(mask==null||now>learnUntil||learnName==""||hero!=learnName||abilityMasks.ContainsKey(hero))return;
 if(prospective!=null&&MaskDiff(mask,prospective)<50&&HudHero(mask)==""){
  abilityMasks[hero]=mask;
  try{SaveData(learnedPath,abilityMasks);}catch{}
  learnName="";
 }else prospective=mask;
}


static int[] AbilityMask(Bitmap b){
 // Two small ability glyphs. Ignore weapon, ammo, and skin-dependent portraits.
 int[] rgb=Patch(b,1505,896,160,90,64,36);
 var rows=new int[72];int count=0;
 for(int i=0;i<2304;i++){
  int c=rgb[i];if(((c>>16)&255)<207||((c>>8)&255)<207||(c&255)<207)continue;
  rows[i/32]|=1<<(i%32);count++;}
 return count>=210&&count<1500?rows:null;}
static int MaskDiff(int[] a,int[] b){
 int sum=0;for(int i=0;i<a.Length;i++){uint x=(uint)(a[i]^b[i]);while(x!=0){x&=x-1;sum++;}}return sum;}
static string HudHero(int[] mask){
 if(mask==null)return "";
 int best=9999,next=9999;string name="";
 foreach(var entry in abilityMasks){
  int score=MaskDiff(mask,entry.Value);
  if(score<best){next=best;best=score;name=entry.Key;}else if(score<next)next=score;}
 return best<125&&next-best>=80?name:"";}


static System.Collections.Generic.Dictionary<string,string[]> Extra(){
 var d=new System.Collections.Generic.Dictionary<string,string[]>();
 if(File.Exists(details))foreach(var line in File.ReadAllLines(details).Skip(1)){
 var fields=line.Split(',');if(fields.Length>=4)d[fields[0]]=fields;}
 return d;}
void Detail(DateTime time,string value,string folder,string start){
 if(time==DateTime.MinValue)return;
 File.AppendAllText(details,(File.Exists(details)?"":"结算时间,段位及变化,录像目录,开始时间,对局模式,地图玩法\r\n")+string.Join(",",Stamp(time),value,Path.GetFileName(folder),start,lastQueue,lastRule)+"\r\n",System.Text.Encoding.UTF8);}
string lastStart="";
void StoreDetail(){
 lastQueue=queue;lastRule=rule;lastFolder=currentFolder;lastStart=playing?Stamp(started):"";lastRankValue=rank;
 try{Detail(finishAt,rank,lastFolder,lastStart);}catch(Exception ex){recording.Text="详情保存失败 "+ex.Message;}
 }

bool meterBusy,probeBusy;class SpanRule {public bool enabled=true;public int pre=15,post=10;}
static string[] eventNames={"消灭","双杀","三杀","四杀及以上","团灭","终极技能","最佳镜头","胜利","死亡","被复活","手动标记"};
static SpanRule Policy(Options o,string name){
 SpanRule rule;if(o.rules.TryGetValue(name,out rule))return rule;
 int i=Array.IndexOf(eventNames,name);
 return new SpanRule{enabled=name=="胜利"?o.win:i!=5&&i!=8&&i!=9,
 pre=i<1||i==10?o.before:new[]{10,15,20,30,30,15,5,30,10,10,30}[i],
 post=i<1||i==10?o.after:new[]{5,8,10,10,10,10,25,10,5,10,10}[i]};
}
static string ModeKey(string q){
 if(string.IsNullOrEmpty(q))return "未识别";
 if(q.StartsWith("角斗领域"))return "角斗领域";
 return q;}
static bool Allowed(Options o,string q){return !o.excluded.Contains(ModeKey(q));}
bool ShouldFilm(DateTime now){
 if(!Allowed(opt,queue)){recording.Text="已跳过 · "+ModeKey(queue);return false;}
 var sec=(now-started).TotalSeconds;
 if(queue==""&&opt.excluded.Length>0&&sec<12){recording.Text="等待模式确认";return false;}
 if(opt.skip&&hudCount<3&&sec<120){recording.Text="等待进入战斗";return false;}return true;
}
int deaths=-1,chain;
DateTime streakTime,probeAt;
Dictionary<string,DateTime> tagged=new Dictionary<string,DateTime>();
static string Special(string s){
 string[] patterns={"四杀|四殺|五杀|五殺|QUADRUPLEKILL|QUINTUPLEKILL","三杀|三殺|TRIPLEKILL","双杀|雙殺|DOUBLEKILL","团灭|團滅|TEAMKILL","全场最佳|全場最佳|PLAYOFTHEGAME","被复活|被復活|你已复活|RESURRECTEDBY","你已阵亡|你被.*消灭|YOUWEREELIMINATED","终极技能击杀|終極技能擊殺|ULTIMATEKILL"};
 string[] keys={"四杀及以上","三杀","双杀","团灭","最佳镜头","被复活","死亡","终极技能"};
 for(int i=0;i<keys.Length;i++)if(System.Text.RegularExpressions.Regex.IsMatch(s,patterns[i]))return keys[i];
 return "";
}
static readonly byte[][] skulls=new string[]{"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQEBAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQEBAQEBAQEBAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQEBAQEBAQEBAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAAAAAQEBAQEBAAAAAQEAAAAAAAAAAAAAAAAAAAEBAAAAAAEBAQEAAAAAAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAEBAQEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQAAAAABAQEBAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQAAAAABAQEBAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQAAAAABAQEBAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEBAQEBAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAQEBAQEBAQAAAAAAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQAAAQEBAQEBAQEBAQEBAAABAQAAAAAAAAAAAAABAQAAAAABAQEBAQEBAQAAAAABAQAAAAAAAAAAAAABAQAAAAAAAAEBAQEAAAAAAAABAQAAAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAAAAQEAAAAAAAAAAAAAAAAAAAEBAAAAAAEBAQEAAAAAAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAAABAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQAAAAABAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQAAAAABAQEBAQEAAAAAAAAAAAAAAAAAAAEBAQEBAQAAAAABAQEBAQEAAAAAAAAAAAAAAAAAAAAAAQEBAQAAAAABAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAQEBAQEBAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAQEBAQEBAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAQEBAQEBAQEBAQEBAAAAAAAAAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAAAAAAAAAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAAAAAAAAAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAAAAAAAAAQEAAAABAQEBAQEBAQEBAQEBAQAAAAEBAAAAAAAAAQEAAAABAQEBAQEBAQEBAQEBAQAAAAEBAAAAAAAAAQEAAAAAAAEBAQEBAQEBAQEAAAAAAAEBAAAAAAAAAQEAAAAAAAAAAAEBAQEAAAAAAAAAAAEBAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAAAAAEBAQAAAAAAAAAAAAABAQEAAAAAAAEBAQEAAAAAAAEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAAABAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQEBAAABAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQAAAAABAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQAAAAABAQEBAQEBAQAAAAAAAAAAAAABAQEBAQEBAQAAAAABAQEBAQEBAQAAAAAAAAAAAAAAAAABAQEBAQAAAAABAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEBAQEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEBAQEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"}.Select(Convert.FromBase64String).ToArray();
static bool Skull(int[] rgb){
 int count=0;for(int i=0;i<900;i++){int c=rgb[i],r=(c>>16)&255;rgb[i]=r>135&&r-((c>>8)&255)>55&&r-(c&255)>30?1:0;count+=rgb[i];}
 if(count<95||count>610)return false;
 foreach(var m in skulls){
 int hit=0,size=0;for(int i=0;i<900;i++){size+=m[i];hit+=m[i]&rgb[i];}
 if(hit*200>76*(size+count))return true;
 }return false;
}
static bool Banner(int[] rgb){
 int reds=0,white=0,edge=0,icon=0,above=0,under=0;
 for(int y=0;y<24;y++)for(int x=25;x<175;x++){
 int c=rgb[y*200+x],r=(c>>16)&255,g=(c>>8)&255,b=c&255;
 bool red=r>118&&r-g>45&&r-b>25,ink=r>186&&g>146&&b>146;
 if(y<=2||y>=21){if(red)edge++;continue;}
 if(y<5||y>18)continue;
 if(red){reds++;if(y<7)above++;if(y>16)under++;}
 if(ink&&x>=38&&x<=87&&y>=7&&y<=16)icon++;
 if(ink&&x>=88&&x<=145)white++;
 }
 return reds>=440&&above>=56&&under>=56&&edge<reds*.28&&icon>=26&&white>=13;
}
class EliminationGate{
 int hits;bool shown;DateTime last,seen;
 public bool Pulse(bool skull,bool banner,DateTime now){
 if(banner){if((now-seen).TotalSeconds>1.05){shown=false;hits=0;}seen=now;hits++;}
 bool rise=banner&&!shown&&hits>=2;if(rise)shown=true;
 if(!skull&&!rise)return false;
 if((now-last).TotalSeconds<(skull?0.95:1.55))return false;
 last=now;return true;
 }
}
EliminationGate gateKills=new EliminationGate();
void Elim(DateTime now){
 chain=(now-streakTime).TotalSeconds<4.5?chain+1:1;
 streakTime=now;
 FlagEvent("消灭",now);
 if(chain>=2)FlagEvent(chain==2?"双杀":chain==3?"三杀":"四杀及以上",now);
}
static string languageUsed="",requested="";
string screenInfo="等待游戏画面",screenName="",lastFrame="",captureType="",gpu="检测中";
double readMs;
DateTime lastPerf;
TimeSpan lastCpu;
object perf;
object Performance(){
 var now=DateTime.UtcNow;var delta=(now-lastPerf).TotalSeconds;
 if(delta>=2)using(var proc=System.Diagnostics.Process.GetCurrentProcess()){
 var t=proc.TotalProcessorTime;
 perf=new{cpu=lastPerf==default(DateTime)?-1:Math.Round((t-lastCpu).TotalSeconds*100/delta/Environment.ProcessorCount,1),ram=proc.WorkingSet64/1048576,
 screenInfo,screenName,lastFrame,captureType,languageUsed,readMs=(int)readMs,grab=(int)captureCost,gpu,encoder=movie==null?"":movie.encoder,
 interval=timer.Interval,history=historyUntil>DateTime.Now,drafts=historyDrafts.ToArray()};
 lastCpu=t;lastPerf=now;}return perf;
}
[StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
struct Adapter{public int cb;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string name;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string desc;public int flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string id,key;}
[DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplayDevices(string name,int i,ref Adapter d,int flags);
static string GraphicsName(){
 var a=new Adapter{cb=Marshal.SizeOf(typeof(Adapter))};var names=new List<string>();
 for(int i=0;EnumDisplayDevices(null,i,ref a,0);i++)if((a.flags&1)!=0)names.Add(a.desc);
 return names.Count>0?string.Join(" / ",names.Distinct()):"未检测到显卡";
}
[DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr w);
[DllImport("user32.dll")]static extern int ReleaseDC(IntPtr w,IntPtr dc);
[DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int op);
static bool WindowCopy(IntPtr h,Graphics g,Size s){
 var src=GetDC(h);if(src==IntPtr.Zero)return false;
 try{var d=g.GetHdc();try{return BitBlt(d,0,0,s.Width,s.Height,src,0,0,0xCC0020);}finally{g.ReleaseHdc(d);}}finally{ReleaseDC(h,src);}
}
DateTime historyUntil,lastHistory,previewUntil;bool previousWindow,retryScreen;string thumbData="";
List<Row> historyDrafts=new List<Row>();
static List<Row> HistoryRows(string lines){
 var rows=new List<Row>();
 foreach(string line in lines.Split('\n')){
 string s=Norm(line);string mapName=FindName(s,Maps);
 string res=s.Contains("胜利")||s.Contains("勝利")||s.Contains("VICTORY")?"胜利":s.Contains("失败")||s.Contains("失敗")||s.Contains("DEFEAT")?"失败":s.Contains("平局")||s.Contains("DRAW")?"平局":"";
 if(mapName==""||res=="")continue;
 var match=System.Text.RegularExpressions.Regex.Match(line,@"20\d\d[-/.]\d{1,2}[-/.]\d{1,2}\s+\d\d?:\d\d");
 DateTime t;rows.Add(new Row{map=mapName,result=res,hero=FindName(s,Heroes),nums=new string[6],queue=s.Contains("竞技")?"竞技":s.Contains("快速")?"快速":"",time=DateTime.TryParse(match.Value,out t)?Stamp(t):""});}
 return rows;
}
static async Task<string> ScanHistory(Bitmap b){
 using(var c=Crop(b,0,90,1920,940,1600,783))return await ReadDigits(c,true);
}
static bool HasFavorite(string f){return File.Exists(f+".keep");}
static void TrimLibrary(string dir,Options config){
 if(!config.cleanup||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return;
 var all=new List<FileInfo>();
 foreach(var folder in new DirectoryInfo(dir).GetDirectories()){
 if(!System.Text.RegularExpressions.Regex.IsMatch(folder.Name,@"^\d{8}_\d{6}_\d{3}$")||(folder.Attributes&FileAttributes.ReparsePoint)!=0)continue;
 all.AddRange(folder.GetFiles("*.mp4").Where(x=>(x.Attributes&FileAttributes.ReparsePoint)==0));}
 long total=all.Sum(f=>f.Length);
 foreach(var f in all.OrderBy(f=>f.LastWriteTimeUtc)){
 if(total<=config.limit*1073741824L)break;
 if(!File.Exists(f.FullName+".managed")||HasFavorite(f.FullName)||f.Name.StartsWith("剪辑")||!System.Text.RegularExpressions.Regex.IsMatch(f.Name,@"^(高光_\d+|\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}_(h264|hevc|av1)_(nvenc|amf|qsv))\.mp4$"))continue;
 try{long len=f.Length;f.Delete();total-=len;File.Delete(f.FullName+".managed");}catch(IOException){}catch(UnauthorizedAccessException){}
 }
}

void BeginGame(IntPtr hwnd,DateTime now){
 if(playing||pending>0||paused||shutting)return;
 if((now-hintTime).TotalSeconds<65&&queueHint!=""&&hintWeight>=queueWeight){
  queue=queueHint;queueWeight=hintWeight;if(rule==""||ruleHint=="攻击 / 护送")rule=ruleHint;}
 queueHint=ruleHint="";hintWeight=0;
 playing=true;started=lastHud=now;attempted=false;gateKills=new EliminationGate();elims=-1;currentFolder="";
 note.Text="已检测到对局    ·    "+now.ToString("HH:mm:ss");
deaths=-1;chain=0;streakTime=DateTime.MinValue;tagged.Clear();}
async Task StartMovie(IntPtr hwnd){
 if(starting||ending||movie!=null||shutting||!playing||!recordEnabled)return;
 attempted=true;int pid;GetWindowThreadProcessId(hwnd,out pid);
 using(var p=System.Diagnostics.Process.GetProcessById(pid))if(!p.ProcessName.Equals("Overwatch",StringComparison.OrdinalIgnoreCase))return;
 starting=true;recording.Text="正在启动游戏窗口录像…";var m=new Movie();
 try{
 if(Space()<5368709120L)throw new Exception("磁盘剩余不足 5 GB");

 await Task.Run(()=>m.Begin(pid,hwnd));
 movie=m;m.Snapshot(hero,map,queue,rule);currentFolder=m.folder;starting=false;
 if(!playing||paused||shutting||!recordEnabled||!Allowed(opt,queue)){await EndMovie();return;}KeyState(m.Clips);
 recording.Text="录制中 · "+m.encoder+m.silentReason;Pulse();}
 catch(Exception e){recording.Text="录像未开启    "+e.Message;}
 finally{starting=false;}}
async Task EndMovie(){
 if(movie==null||ending)return;
 ending=true;KeyState(false);var m=movie;m.meta=Json(new{queue,rule,hero,map});movie=null;recording.Text="正在保存录像并剪辑高光…";
 try{await Task.Run(()=>{m.End();try{TrimLibrary(Path.GetDirectoryName(m.folder),opt);}catch(IOException){}catch(UnauthorizedAccessException){}});recording.Text=(m.Rolling?"循环缓存已结束 · ":"录像已保存 · ")+Directory.GetFiles(m.folder,"高光*.mp4").Length+" 段高光";}
 catch(Exception ex){recording.Text="录像异常    "+ex.Message;}
 finally{ending=false;Scan();}}
void StopGame(){
 if(movie!=null)videoJob=EndMovie();
 matchSerial++;heroBoardTime=lastHudIcon=DateTime.MinValue;ClearVotes();ResetMode();queuedBoardMode=null;liveLabels=new MatchLabels();learnName="";prospective=null;queue=rule=queueHint=ruleHint=hudGuess="";hudRepeats=0;lastReadMode=DateTime.MinValue;playing=false;hudCount=boardCount=0;elims=-1;lastNames=DateTime.MinValue;}
void Abandon(){
 StopGame();previous=hero=map=rank=rankCandidate=currentFolder="";recent=null;hits=candidate=0;Display(null);}
async void ClosingApp(object sender,FormClosingEventArgs e){
 if(closedReady)return;e.Cancel=true;if(shutting)return;shutting=true;
 timer.Stop();StopTab();if(!busy)ReleaseFrame();session++;if(pending>0)Commit(DateTime.Now);StopGame();
 await Task.Yield();try{await videoJob;}catch{}closedReady=true;Close();}
static IntPtr gameWindow;
void UpdateContext(){
 context.Text=(playing?"对局中    ":"")+ (hero==""?"英雄待识别":hero)+"     /     "+(map==""?"地图待识别":map)+"     /     "+(rank==""?(lastRankValue==""?"暂无段位":lastRankValue):rank);}
void FlagEvent(string why,DateTime now){
DateTime prior;if(movie==null||!movie.Clips||!Policy(opt,why).enabled||(tagged.TryGetValue(why,out prior)&&(now-prior).TotalSeconds<(why=="消灭"?0.8:why=="手动标记"?0.4:4)))return;tagged[why]=now;movie.Mark(why);lastNotice=now;recording.Text="录制中 · 已标记 "+why;}

static bool BoardFrame(Bitmap b){
 int[] rgb=Patch(b,312,160,847,332,120,46,2,19,16);
 int light=0,blue=0;
 for(int i=1;i<119;i++){
  int p=rgb[240+i];if(((p>>16)&255)>155&&((p>>8)&255)>155&&(p&255)>155)light++;
  p=rgb[2160+i];int r=(p>>16)&255;if((p&255)>r+40&&((p>>8)&255)>r+30)blue++;}
 return light>85&&blue>58;}
[DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
readonly Timer tabPoll=new Timer{Interval=15};
bool tabDown;volatile bool urgent;
Task readerWarmup;
 static async Task WarmReader(){
  try{using(var image=new Bitmap(128,48))await ReadDigits(image);}catch{}
 }
 DateTime boostUntil,nextAttempt,lastMenuPass;
 readonly int[] menuSample=new int[48*27];
 int stableMenu;
 bool SameMenu(Bitmap b,DateTime now){
  var p=Patch(b,0,0,1920,1080,48,27);int changed=0;bool identical=true;
  for(int i=0;i<menuSample.Length;i++){
   int a=p[i],v=menuSample[i];if(a!=v)identical=false;
   if(Math.Abs((a&255)-(v&255))+Math.Abs(((a>>8)&255)-((v>>8)&255))+Math.Abs(((a>>16)&255)-((v>>16)&255))>30)changed++;
  }
  if(changed>2){Array.Copy(p,menuSample,menuSample.Length);stableMenu=0;}
  else if(stableMenu<10)stableMenu++;
  // Identical menu samples need no repeated text scan. A change or Tab bypasses this path.
  double refresh=identical&&stableMenu>=5?24.0:changed==0?8.0:2.85;
  if(stableMenu>=2&&(now-lastMenuPass).TotalSeconds<refresh)return true;
  lastMenuPass=now;return false;
 }
bool TabHeld(){return gameWindow!=IntPtr.Zero&&gameWindow==GetForegroundWindow()&&(GetAsyncKeyState(9)&0x8000)!=0;}
[StructLayout(LayoutKind.Sequential)]
struct InputDevice {public ushort page,usage;public uint flags;public IntPtr target;}
[StructLayout(LayoutKind.Sequential)]
struct KeyboardPacket {
 public uint type,size;public IntPtr device,param;
 public ushort scan,flags,reserved,key;public uint message,extra;
}
[DllImport("user32.dll")]static extern bool RegisterRawInputDevices(ref InputDevice dev,uint n,uint size);
[DllImport("user32.dll")]static extern uint GetRawInputData(IntPtr handle,uint command,out KeyboardPacket packet,ref uint size,uint header);
bool listening,checkedInput;
void StartTab(){
 if(checkedInput)return;
 checkedInput=true;
 // Observe device messages only while the game owns the foreground. Keep normal key delivery.
 var dev=new InputDevice{page=1,usage=6,flags=0x100,target=Handle};
 listening=RegisterRawInputDevices(ref dev,1,(uint)Marshal.SizeOf(typeof(InputDevice)));
 tabPoll.Tick-=PollTab;tabPoll.Tick+=PollTab;
 if(!listening)tabPoll.Start();
}
void StopTab(){
 tabPoll.Stop();boostUntil=DateTime.MinValue;tabDown=urgent=checkedInput=false;
 if(listening){
 var dev=new InputDevice{page=1,usage=6,flags=1};
 RegisterRawInputDevices(ref dev,1,(uint)Marshal.SizeOf(typeof(InputDevice)));listening=false;}
}
protected override void OnHandleDestroyed(EventArgs e){StopTab();base.OnHandleDestroyed(e);}
void DeviceTab(IntPtr h){
 if(!listening||paused||shutting||gameWindow==IntPtr.Zero||gameWindow!=GetForegroundWindow())return;
 KeyboardPacket p;uint size=(uint)Marshal.SizeOf(typeof(KeyboardPacket));
 uint expected=size;if(GetRawInputData(h,0x10000003,out p,ref size,(uint)(8+2*IntPtr.Size))!=expected||p.type!=1||p.key!=9)return;
 OnTabKey((p.flags&1)==0);
}
// When Tab arrives before the game paints the board, request one follow-up
// near the next rendered frame. No global timer resolution changes.
[DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",ExactSpelling=true)]
static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateBoardTimer(IntPtr security,IntPtr name,uint flags,uint access);
[DllImport("kernel32.dll")]
static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,ref long due,int period,IntPtr callback,IntPtr arg,bool resume);
[DllImport("kernel32.dll")]
static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle obj,uint timeout);
static bool WaitForBoardFrame(DateTime at){
 long due=(DateTime.Now-at).Ticks;
 if(due>=0)return true;
 using(var handle=CreateBoardTimer(IntPtr.Zero,IntPtr.Zero,2,0x100002)){
  if(handle.IsInvalid||!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,false))return false;
  return WaitForSingleObject(handle,50)==0;
 }
}
DateTime plannedRetry;
async void FollowBoard(DateTime generation){
 if(!listening||generation==DateTime.MinValue||plannedRetry==generation)return;
 var at=generation.AddMilliseconds(-264);
 if(DateTime.Now>=at)return;
 plannedRetry=generation;
 nextAttempt=at.AddMilliseconds(6);
 bool ready;
 try{ready=await Task.Run(()=>WaitForBoardFrame(at));}catch{return;}
 if(!ready||generation!=boostUntil||paused||shutting||!listening||busy||DateTime.Now>=nextAttempt)return;
 nextAttempt=DateTime.Now;
 PollTab(null,EventArgs.Empty);
}

void OnTabKey(bool down){
 if(down&&!tabDown){
  var now=DateTime.Now;boostUntil=now.AddMilliseconds(285);nextAttempt=now;urgent=true;
  tabDown=true;tabPoll.Start();PollTab(null,EventArgs.Empty);
 }else tabDown=down;
}
void PollTab(object sender,EventArgs e){
 var now=DateTime.Now;
 if(paused||shutting||(!busy&&(now-lastGame).TotalSeconds>2)){StopTab();return;}
 if(!listening){
  bool down=TabHeld();
  if(down&&!tabDown){boostUntil=now.AddMilliseconds(285);nextAttempt=now;urgent=true;}
  tabDown=down;
 }
 if(now>boostUntil){urgent=false;if(listening)tabPoll.Stop();return;}
 if(!busy&&now>=nextAttempt){
  urgent=false;nextAttempt=now.AddMilliseconds((boostUntil-now).TotalMilliseconds>220?12:32);
  Tick(null,EventArgs.Empty);
 }
}

void ApplyReadyLabels(){
 if(busy||shutting||paused)return;
 if(!playing&&boardCount>0&&pending==0&&(DateTime.Now-lastSaved).TotalSeconds>=18&&labelResult!=null&&labelResult[0]!=""&&labelResult[1]!="")BeginGame(gameWindow,DateTime.Now);
 if(!playing)return;
 var pair=System.Threading.Interlocked.Exchange(ref labelResult,null);if(pair==null)return;
 string h=hero,m=map;
 Labels(pair,DateTime.Now,gameWindow);
 if(h!=hero||m!=map){if(movie!=null)movie.Snapshot(hero,map,queue,rule);UpdateContext();Pulse();}
}
static bool Progresses(string[] old,string[] now){
 if(old==null)return true;
 for(int i=0;i<6;i++){
 int d=int.Parse(now[i])-int.Parse(old[i]);
 if(d<0||d>(i<3?8:6000))return false;
 }
 return true;
}

async void Tick(object sender,EventArgs e){
 if(busy||paused||shutting)return;
 busy=true;DateTime now=DateTime.Now;int token=session;
 try{
 if(pending>0&&!resultWritten&&(now-finishAt).TotalMilliseconds>650){try{SaveResult();}catch(Exception ex){note.Text=ex.Message;}}
 if(pending>0&&(now-finishAt).TotalSeconds>(movie!=null&&movie.Clips?Math.Max(12,Math.Max(Policy(opt,"胜利").post+1,Policy(opt,"最佳镜头").enabled?26:0)):12)&&(movie==null||!movie.Clips||!movie.NeedsTail(now)||(now-finishAt).TotalSeconds>90))Commit(now);
 if(playing&&pending==0&&fallbackEnd!=DateTime.MinValue&&now>=fallbackEnd){Abandon();lastSaved=now;}
 if(movie!=null&&(now-lastDisk).TotalSeconds>5){
movie.Sweep(); lastDisk=now;if(movie.process.HasExited||Space()<3221225472L||(now-movie.zero).TotalMinutes>75){
 videoJob=EndMovie();recordEnabled=false;note.Text="录像已停，请检查磁盘空间或录像进程";}}
 if(!playing&&recent!=null&&(now-statsAt).TotalSeconds>120&&pending==0){recent=null;Display(null);}
 if(playing&&pending==0&&((now-lastGame).TotalSeconds>55||(now-lastHud).TotalSeconds>155)){
 Abandon();note.Text="长时间未看到对局，已停止本次记录";}
 {
 // Capture can wait for the compositor. Keep it off the UI thread and never queue a second frame.
 var captureTime=System.Diagnostics.Stopwatch.StartNew();
 var b=await Task.Run(()=>CaptureGame());
 if(token!=session||shutting)return;
 now=DateTime.Now;
 bool wasPlaying=playing;var priorStats=recent;
 string priorHero=hero,priorMap=map,priorRank=rank,priorQueue=queue,priorRule=rule;
 if(b!=null)captureCost=captureCost*0.75+Math.Min(80,captureTime.Elapsed.TotalMilliseconds)*0.25;
 else captureCost=0;
 if(b==null){StopTab();tabDown=urgent=false;stableMenu=0;blackSince=DateTime.MinValue;ReleaseFrame();Cadence(playing?450:1250);state.Text=movie==null?"等待守望先锋进入前台":"游戏后台    ·    仍在录像";return;}
 if(listening&&tabDown&&!TabHeld())tabDown=false;lastGame=now;if(readerWarmup==null&&reader==null)readerWarmup=Task.Run(()=>WarmReader());var hwnd=gameWindow;StartTab();lastFrame=now.ToString("HH:mm:ss");
 if(previewUntil>now&&!BlackFrame(b)){
 previewUntil=DateTime.MinValue;
 thumbData=await Task.Run(()=>{using(var s=new MemoryStream())using(var shot=new Bitmap(b,800,(int)(800.0*b.Height/b.Width))){
 shot.Save(s,System.Drawing.Imaging.ImageFormat.Jpeg);return "data:image/jpeg;base64,"+Convert.ToBase64String(s.ToArray());}});
 if(token!=session||shutting)return;
 }
 if(historyUntil>now&&!playing){if((now-lastHistory).TotalSeconds>2){lastHistory=now;var list=await Task.Run(()=>ScanHistory(b));if(token!=session||shutting)return;foreach(var draft in HistoryRows(list))if(historyDrafts.Count<50&&!historyDrafts.Any(d=>d.time==draft.time&&d.map==draft.map&&d.result==draft.result))historyDrafts.Add(draft);}Cadence(900);return;}
 if(BlackFrame(b)){if(previousWindow&&opt.grab=="自动"){previousWindow=false;retryScreen=true;}
  if(blackSince==DateTime.MinValue)blackSince=now;
  if((now-blackSince).TotalSeconds>=6){
   captureNote="持续黑屏，建议无边框全屏";state.Text="抓屏全黑，请尝试无边框全屏";
   if(!blackHint){
    blackHint=true;Pulse();
    }
  }
  Cadence(420);return;
 }
 blackSince=DateTime.MinValue;
 bool cooling=!playing&&(now-lastSaved).TotalSeconds<18;
 state.Text=cooling?"结算去重中":"●  自动识别中";
 bool fastBoard=false;bool board=false,hud=false,notice=false,banner=false,layout=false;
 string[] nums=null,names=null;int result=0;string progress="";
 bool canRank=(now-lastRank).TotalSeconds>1.2;
 string[] detected=null;int[] iconMask=null;
 bool probeMode=(now-lastReadMode).TotalSeconds>(playing?4.0:1.8)&&(queue==""||queueWeight<5);
 bool confirmingTitle=modeHits==1&&(now-modeSeen).TotalSeconds<0.8;
 bool probeTitle=(now-lastVisual).TotalSeconds>(confirmingTitle?0.07:playing?1.0:0.30);
 bool skippedMenu=false,testedTitle=false,readWords=false,banStrip=false;
 bool probeIcons=(now-lastHudIcon).TotalSeconds>(hudGuess!=""&&hudGuess!=hero&&hudRepeats<3?0.14:0.38);
 var labels=liveLabels;
 bool canName=(now-lastNames).TotalSeconds>(boardCount>0?0.65:1.1);bool requestedLabel=false;
 bool needLabel=boardCount<2||((heroVotes==1||mapVotes==1)&&(now-lastNames).TotalMilliseconds>=200&&boardCount<6);
 bool checkText=playing&&(now-lastOcr).TotalSeconds>(movie!=null&&movie.Clips?1.2:2.5);string special="";
 await Task.Run(async delegate{
 if(!playing&&!cooling&&hudCount==0&&boardCount==0&&!urgent&&!tabDown&&!confirmingTitle&&pending==0&&now>boostUntil){
  if(SameMenu(b,now)){skippedMenu=true;return;}
 }else stableMenu=0;
 var modern=cooling?null:Locate(b,(canName||needLabel)&&(map==""||mapVotes<2||boardCount==0||queue.StartsWith("角斗领域")));layout=modern==null&&RankLayout(b);if(layout&&canRank&&!urgent&&now>boostUntil)progress=await ReadRank(b);
 if(cooling){
  if(!layout&&probeTitle){testedTitle=true;detected=VisualMode(b);}
  return;}
 fastBoard=modern!=null;board=modern!=null||BoardFrame(b);
 if(board){if((modern==null||!modern.centered)&&(canName||needLabel)&&labelResult==null&&(nameWorker==null||nameWorker.IsCompleted)){requestedLabel=true;RequestLabels(b,modern,labels,token,matchSerial);}nums=modern!=null?NewBoard(b,modern):Board(b);
 if(modern!=null&&modern.kind!="")detected=new[]{modern.kind,"","board"};
 else if(boardCount<2&&queue=="")banStrip=HasBanStrip(b);
 if(boardCount==0&&detected==null&&(queueWeight<5||rule=="")){
  // Pass independent patches to the mode reader. Never delay the next scoreboard sample.
  if(modeWork==null||modeWork.IsCompleted){
   var left=MenuTile(b,10,5,870,158);var right=MenuTile(b,1170,0,740,150);
   modeWork=ReadBoardLabels(left,right,token,matchSerial);
  }
 }}
 else{
 hud=StrongHud(b);
 if(hud&&probeIcons)iconMask=AbilityMask(b);
 if(probeTitle&&!layout&&pending==0&&(!playing||!hud||queue=="")){
  detected=VisualMode(b);testedTitle=true;
 }
 if(detected==null&&!urgent&&DateTime.Now>boostUntil&&!hud&&canName&&!layout&&(!playing||map==""&&(now-started).TotalSeconds<30)){names=await SelectHero(b);if(names!=null)hud=true;}
 if(pending==0&&(now-lastSaved).TotalSeconds>=18){
 result=await Outcome(b,false);
 if(result==0&&layout)result=await Outcome(b,true);if(result!=0)detected=null;}
 if(playing&&result==0&&pending==0&&!layout&&movie!=null&&movie.Clips){
notice=Skull(Patch(b,930,510,60,60,30,30));banner=Banner(Patch(b,760,806,400,48,200,24));if(checkText&&!urgent&&DateTime.Now>boostUntil){string words=Norm(await TextAt(b,621,575,678,181,3,1));special=Special(words);}}
if(!urgent&&DateTime.Now>boostUntil&&checkText&&special==""&&(pending>0||!hud||notice)&&(now-probeAt).TotalSeconds>1.8){probeAt=now;special=Special(Norm(await TextAt(b,395,52,1130,360,3,1)));} if(!layout&&result==0&&pending==0){

  if(!urgent&&DateTime.Now>boostUntil&&detected==null&&probeMode&&(menuTask==null||menuTask.IsCompleted)){
    readWords=true;
    var snap=new ModeRegions(b,hud);
    int serial=matchSerial;
    menuTask=Task.Run(async delegate{
     try{using(snap){
      var words=await ReadMenu(snap);
      if(token!=session||serial!=matchSerial||shutting||words==null)return;
      BeginInvoke(new Action(()=>{if(token!=session||serial!=matchSerial||shutting||paused)return;
       if((DateTime.Now-now).TotalSeconds>2||lastVisual>now&&modeSeen>now)return;
       ApplyMode(words,DateTime.Now,playing);
       if(movie!=null)movie.Snapshot(hero,map,queue,rule);
       UpdateContext();Pulse();}));
     }}catch{}
    });
   }
 }}});
 if(token!=session||shutting)return;if(requestedLabel)lastNames=now;var boardPair=System.Threading.Interlocked.Exchange(ref labelResult,null);readMs=captureTime.Elapsed.TotalMilliseconds;
 if(board||cooling)stableMenu=0;if(testedTitle)lastVisual=now;if(readWords)lastReadMode=now;
 if(layout&&canRank)lastRank=now;
 if(progress!=""){
 if(progress==rankCandidate){
 if(playing)RankedLabel();if(cooling&&lastQueue=="")lastQueue="竞技";
 if(cooling&&progress!=lastRankValue){
 Detail(lastSaved,progress,lastFolder,lastStart);lastRankValue=progress;RefreshList();}
 else if(!cooling)rank=progress;
 }rankCandidate=progress;}
 if(cooling){
  if(ApplyMode(detected,now,false)){BeginGame(hwnd,now);lastHud=now;Pulse();}
  Cadence(modeHits==1&&testedTitle&&detected!=null?105:layout?280:450);UpdateContext();return;}
 if(checkText&&!board)lastOcr=now;
 if(board||hud)lastHud=now;if(board&&nums!=null&&!urgent){boostUntil=DateTime.MinValue;if(listening)tabPoll.Stop();}
 if(banStrip)detected=new[]{"竞技","","ban"};
 bool selection=ApplyMode(detected,now,playing);
 var boardMode=System.Threading.Interlocked.Exchange(ref queuedBoardMode,null);if(boardMode!=null)ApplyMode(boardMode,now,playing||board);

 if(board||!hud){hudRepeats=0;hudGuess="";}
 if(hud&&probeIcons){
  lastHudIcon=now;
  LearnAbility(iconMask,now);string guessed=HudHero(iconMask);
  if(guessed==hudGuess)hudRepeats++;else{hudGuess=guessed;hudRepeats=1;}
  if((hudRepeats>=3||hudRepeats==2&&hero==""&&guessed!=""&&MaskDiff(iconMask,abilityMasks[guessed])<50)&&guessed!=""&&(now-heroBoardTime).TotalSeconds>2)hero=guessed;}
 if(playing&&pending==0&&selection&&detected!=null&&detected[2]=="title"&&(now-started).TotalSeconds>75&&(now-lastTitleBoundary).TotalSeconds>45&&!hud&&!board){string q=detected[0];Abandon();queue=q;lastTitleBoundary=now;BeginGame(hwnd,now);boardPair=null;}
 if(captureNote.StartsWith("持续黑屏"))captureNote="已恢复画面，等待记分板";
 if(board&&boardCount==0)captureNote="检测到记分板，等待读数";
 hudCount=hud?hudCount+1:0;boardCount=board?boardCount+1:0;
 if(!playing&&result==0&&(selection||fastBoard&&(nums!=null||boardPair!=null&&boardPair[0]!="")||boardCount>=2||hudCount>=4||(!board&&names!=null)))BeginGame(hwnd,now);
 if(detected==null&&!hud&&!board&&canName&&!skippedMenu&&!urgent&&now>boostUntil)lastNames=now;if(names!=null){lastNames=now;Labels(names,now,hwnd);}Labels(boardPair,now,hwnd);if(movie!=null)movie.Snapshot(hero,map,queue,rule);
 if(playing)rule=ChooseRule(rule,map,queue);
 if(playing&&recordEnabled&&!attempted&&!starting&&!ending&&pending==0&&ShouldFilm(now))videoJob=StartMovie(hwnd);else if(movie!=null&&!Allowed(opt,queue)&&queue!=""){videoJob=EndMovie();}
if(special=="最佳镜头"&&playing&&pending==0&&(now-started).TotalSeconds>65&&fallbackEnd==DateTime.MinValue)fallbackEnd=now.AddSeconds(Policy(opt,special).enabled?Policy(opt,special).post:4);
 if(special!=""&&(pending==0||special=="最佳镜头"&&!tagged.ContainsKey(special)))FlagEvent(special,now);if(playing&&pending==0&&movie!=null&&movie.Clips&&gateKills.Pulse(notice,banner,now))Elim(now);
 bool unconfirmed=nums!=null&&(previous!=string.Join(",",nums)||(now-previousAt).TotalSeconds>=3);
 int before=pending;Observe(nums,result,now,fastBoard);
 if(before==0&&pending==1)FlagEvent("胜利",now);
 if(nums!=null&&recent==nums){
 int next=int.Parse(nums[0]);int d=int.Parse(nums[2]);if(deaths>=0&&d>deaths&&d-deaths<=3)FlagEvent("死亡",now);deaths=d;
 elims=next;}
 bool confirming=(board&&(boardCount<2||unconfirmed))||(result>0&&pending==0)||(hud&&!playing);
 // Reduce capture frequency if display readback regularly blocks.
 int activeMs=captureCost>22?220:captureCost>12?155:movie!=null&&movie.Clips?110:125;
 Cadence(confirming?38:board?(boardCount>=5&&nums!=null?205:115):modeHits==1&&testedTitle&&detected!=null?105:pending>0?400:playing?activeMs:stableMenu>=10?1050:stableMenu>=5?800:stableMenu>=3?480:330);
 UpdateContext();
 if(priorQueue!=queue||priorRule!=rule||wasPlaying!=playing||before!=pending||priorHero!=hero||priorMap!=map||priorRank!=rank||
   (recent!=priorStats&&recent!=null&&(priorStats==null||!recent.SequenceEqual(priorStats))))Pulse();}
 }catch(Exception ex){Cadence(500);state.Text="本次检测未完成";note.Text=ex.Message;}finally{busy=false;if(paused||shutting){StopTab();ReleaseFrame();}else{if(labelResult!=null)ApplyReadyLabels();
 if(playing&&queuedBoardMode!=null){var ready=System.Threading.Interlocked.Exchange(ref queuedBoardMode,null);ApplyMode(ready,DateTime.Now,true);if(movie!=null)movie.Snapshot(hero,map,queue,rule);UpdateContext();Pulse();}
 if(!urgent&&listening&&DateTime.Now<boostUntil)FollowBoard(boostUntil);
 if(urgent&&DateTime.Now<=boostUntil)BeginInvoke(new Action(()=>PollTab(null,EventArgs.Empty)));}}}


[DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
[DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out Rect r);
[DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point p);
[StructLayout(LayoutKind.Sequential)]struct Rect{public int x,y,w,h;}
Label note=new Label(),state=new Label();


string[] fields={"消灭","助攻","死亡","伤害","治疗","减伤"};
string file=Path.Combine(Application.StartupPath,"战绩.csv");
bool busy,paused;
Timer timer=new Timer{Interval=280};
int candidate,hits,pending,session;
string previous="";
string[] recent;
DateTime statsAt,seenAt,finishAt,lastSaved;

static string[] titles={"","胜利","失败","平局"};
[STAThread]static void Main(){
 SetProcessDPIAware();Application.EnableVisualStyles();
 using(var gate=new System.Threading.Mutex(false,"Local\\WatchLog_Auto_Single")){
 try{if(!gate.WaitOne(0)){if(!GameActive()&&System.Diagnostics.Process.GetProcessesByName("Overwatch").Length==0&&!Environment.GetCommandLineArgs().Contains("--tray"))using(var notify=new NotifyIcon{Visible=true,Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath),Text="WatchLog 2"}){notify.ShowBalloonTip(2600,"WatchLog 已在运行","请先在托盘退出原来的 WatchLog，再打开新版。",ToolTipIcon.Info);System.Threading.Thread.Sleep(2600);}return;}}catch(System.Threading.AbandonedMutexException){}
 Application.Run(new WatchLog());}}
bool resultWritten;
void SaveResult(){
 if(resultWritten)return;
 bool valid=recent!=null&&statsAt>=started.AddSeconds(-3);
 string line=string.Join(",",new[]{finishAt.ToString("yyyy-MM-dd HH:mm:ss"),titles[pending],hero,map}.Concat(valid?recent:new string[6]));
 File.AppendAllText(file,(File.Exists(file)?"":"时间,结果,英雄,地图,消灭,助攻,死亡,伤害,治疗,减伤\r\n")+line+"\r\n",System.Text.Encoding.UTF8);
 resultWritten=true;StoreDetail();lastSaved=finishAt;UpdateContext();note.Text=finishAt.ToString("HH:mm:ss")+"    本局"+titles[pending]+"，已保存"+(valid?"    ·    数据采集于 "+statsAt.ToString("HH:mm:ss"):"    ·    未获取可靠的个人数据");
 RefreshList();}
void Commit(DateTime now){try{SaveResult();StopGame();hero=map=rank=rankCandidate=currentFolder="";pending=candidate=hits=0;recent=null;previous="";Display(null);RefreshList();
 }catch(Exception ex){note.Text="保存失败，请关闭占用 CSV 的程序。"+ex.Message;}}
DateTime previousAt;
void Observe(string[] nums,int result,DateTime now,bool fastBoard=false){
 if((now-lastSaved).TotalSeconds<18&&!playing)return;
 if(nums!=null){
 string key=string.Join(",",nums);
 if(previous==key&&(now-previousAt).TotalSeconds<3||fastBoard&&Progresses(recent,nums)){
 if(recent==null||!recent.SequenceEqual(nums)){
 Display(nums);note.Text="本人记分板    ·    "+now.ToString("HH:mm:ss")+"    记分板已读取";}
 if(boardCount<=2||!captureNote.StartsWith("已读取"))captureNote="已读取 · "+now.ToString("HH:mm:ss");
 recent=nums;statsAt=now;}
 previous=key;previousAt=now;}
 if(result==0||pending!=0||(now-lastSaved).TotalSeconds<18)return;
 if(result==candidate&&(now-seenAt).TotalSeconds<3)hits++;else hits=1;
 candidate=result;seenAt=now;
 if(hits>=2){resultWritten=false;pending=result;finishAt=now;note.Text="识别到"+titles[result]+"，正在合并本局数据…";}}

double captureCost;
Bitmap captureBuffer;
void ReleaseFrame(){
 if(captureBuffer!=null){captureBuffer.Dispose();captureBuffer=null;}
}
int validatedPid;IntPtr validatedHwnd;bool isOverwatch;DateTime validateUntil;
Bitmap CaptureGame(){
 IntPtr h=GetForegroundWindow();if(h==IntPtr.Zero)return null;int pid;GetWindowThreadProcessId(h,out pid);
 if(pid<=0)return null;
 var clock=DateTime.UtcNow;
 if(h!=validatedHwnd||pid!=validatedPid||clock>=validateUntil){
  using(var process=System.Diagnostics.Process.GetProcessById(pid))isOverwatch=process.ProcessName.Equals("Overwatch",StringComparison.OrdinalIgnoreCase);
  validatedHwnd=h;validatedPid=pid;validateUntil=clock.AddSeconds(3);
 }
 if(!isOverwatch)return null;
 Rect r;Point pt=Point.Empty;
 if(!GetClientRect(h,out r)||!ClientToScreen(h,ref pt)||r.w<800||r.h<450)return null;
 if(h!=GetForegroundWindow())return null;gameWindow=h;
 if(captureBuffer==null||captureBuffer.Width!=r.w||captureBuffer.Height!=r.h){
 ReleaseFrame();captureBuffer=new Bitmap(r.w,r.h);}
using(var g=Graphics.FromImage(captureBuffer)){bool window=opt.grab=="窗口"||(opt.grab=="自动"&&!retryScreen&&blackSince!=DateTime.MinValue);retryScreen=false;if((window||previousWindow&&opt.grab=="自动")&&WindowCopy(h,g,captureBuffer.Size)){captureType="窗口";previousWindow=true;}else{g.CopyFromScreen(pt,Point.Empty,captureBuffer.Size);captureType="屏幕";previousWindow=false;}}var scr=Screen.FromHandle(h);screenName=scr.DeviceName+" · "+scr.Bounds.Width+" × "+scr.Bounds.Height;screenInfo=r.w+" × "+r.h+" · "+(r.w==scr.Bounds.Width&&r.h==scr.Bounds.Height?"全屏尺寸":"窗口尺寸")+" · "+((double)r.w/r.h).ToString("F2");
 return h==GetForegroundWindow()?captureBuffer:null;
}
void Cadence(int ms){if(timer.Interval!=ms)timer.Interval=ms;}


class Options {public bool curated=true;
 public int fps=30,height=1080,mbps=8,before=30,after=10;
 public bool light=false,narrow=false,skip=false,only=false,system=false,mic=false,cleanup=false;public int gain=100,limit=30,key=8;public string codec="h264",lang="",grab="自动",input="",output="";public string[] excluded=new string[0];public Dictionary<string,SpanRule> rules=new Dictionary<string,SpanRule>();
 public bool audio=true,clips=true,win=true,tray=false,confirm=true,compact=false;
}
static Options opt=new Options();
static string prefs=Path.Combine(root,"偏好2.json"), corrections=Path.Combine(root,"校对.json");
static string cache=Path.Combine(root,"索引");
static string ffmpeg=Path.Combine(root,"lib","engine.exe");
static T LoadData<T>(string p) where T:class,new(){
 if(p==prefs&&!File.Exists(p))p=Path.Combine(root,"偏好.json");if(!File.Exists(p))return new T();return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<T>(File.ReadAllText(p))??new T();}
static void SaveData(string p,object o){
 var tmp=p+".tmp";Write(tmp,Json(o));if(File.Exists(p))File.Replace(tmp,p,p+".bak");else File.Move(tmp,p);}
class Row {
 public string time="",queue="",rule="",hero="",map="",result="",rank="",folder="",start="",memo="";public string[] nums=new string[6];public bool edited;
}
class Tape{public bool ownLabel;
 public string id,folder,title,time,thumb,uri,hero="",map="",queue="",rule="",kind;public bool favorite;
 public double seconds;public long size;
 public EventItem[] events=new EventItem[0];
}
Dictionary<string,string> paths=new Dictionary<string,string>();
List<Tape> tapes=new List<Tape>();
Dictionary<string,Row> changes;
List<Row> Rows(){
 var all=new Dictionary<string,Row>();var extra=Extra();
 if(File.Exists(file))foreach(var line in File.ReadAllLines(file).Skip(1)){
 var a=line.Split(',');if(a.Length!=10)continue;string[] e;extra.TryGetValue(a[0],out e);
 all[a[0]]=new Row{time=a[0],hero=a[2],map=a[3],result=a[1],nums=a.Skip(4).ToArray(),rank=e==null?"":e[1],folder=e==null?"":e[2],start=e==null?"":e[3],queue=e!=null&&e.Length>=6?e[4]:"",rule=e!=null&&e.Length>=6?e[5]:""};}
 foreach(var kv in changes)all[kv.Key]=kv.Value;
 return all.Values.OrderByDescending(v=>v.time).ToList();}
void RefreshList(){
 try{var rows=Rows();if(lastSaved==DateTime.MinValue&&rows.Count>0){
 var a=rows.FirstOrDefault(r=>!r.edited&&r.result!="");DateTime dt;if(a!=null&&DateTime.TryParse(a.time,out dt)){
 lastSaved=dt;lastRankValue=a.rank;lastFolder=a.folder;lastStart=a.start;lastQueue=a.queue;lastRule=a.rule;}}
 Push("rows",rows);}catch(Exception ex){Error(ex);}}
static string Quote(string s){return "\""+s.Replace("\"","")+"\"";}
static string RunFF(string args){
 var info=new System.Diagnostics.ProcessStartInfo(ffmpeg,"-nostdin -hide_banner "+args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden,RedirectStandardError=true,StandardErrorEncoding=utf};
 using(var p=System.Diagnostics.Process.Start(info)){
 try{p.PriorityClass=System.Diagnostics.ProcessPriorityClass.BelowNormal;}catch(System.InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
 var log=p.StandardError.ReadToEndAsync();
 if(!p.WaitForExit(60000)){p.Kill();throw new Exception("视频处理超时");}
 var text=log.Result;if(p.ExitCode!=0)throw new Exception("无法读取或导出该视频，请确认文件已完成录制。");return text;}}
static string SlicePath(string f,string target,double at){
 string cmd="-threads 2 -ss "+at.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+" -i "+Quote(f)+" -frames:v 1 -q:v 3 -y "+Quote(target);
 return RunFF(cmd);}
static async Task<Tape> ScanMovie(string f,string id,bool search){
 string dir=Path.GetDirectoryName(f),name=Path.GetFileNameWithoutExtension(f);
 string path=Path.Combine(cache,id+".json"),jpg=Path.Combine(cache,id+".jpg");
 Tape tape;try{tape=LoadData<Tape>(path);}catch{tape=new Tape();}
 if(tape.id==null||!File.Exists(jpg)){
 tape.id=id;tape.folder=Path.GetFileName(dir);tape.size=new FileInfo(f).Length;tape.time=Stamp(File.GetCreationTime(f));
 DateTime dt;if(DateTime.TryParseExact(tape.folder,"yyyyMMdd_HHmmss_fff",null,System.Globalization.DateTimeStyles.None,out dt))tape.time=Stamp(dt);
 tape.kind=name.StartsWith("高光")?"高光":name.StartsWith("剪辑")?"剪辑":"原片";
 tape.uri="https://media.watchlog.local/"+Uri.EscapeDataString(tape.folder)+"/"+Uri.EscapeDataString(Path.GetFileName(f));
 tape.title=name;tape.thumb="https://cache.watchlog.local/"+id+".jpg";
 string first=SlicePath(f,jpg,0);
 var duration=System.Text.RegularExpressions.Regex.Match(first,@"Duration:\s*(\d+):(\d+):([\d.]+)");
 if(duration.Success)tape.seconds=int.Parse(duration.Groups[1].Value)*3600+int.Parse(duration.Groups[2].Value)*60+double.Parse(duration.Groups[3].Value,System.Globalization.CultureInfo.InvariantCulture);
 if(tape.seconds>2)SlicePath(f,jpg,Math.Min(tape.seconds*.49,86));
 if(tape.kind=="原片"){
 var list=Path.Combine(dir,"事件.json");
 if(File.Exists(list))try{tape.events=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<EventItem[]>(File.ReadAllText(list))??new EventItem[0];}catch{}
 if(search&&tape.seconds>4&&!File.Exists(Path.Combine(dir,"对局.json"))){
 string tmp=Path.Combine(cache,id+"-scan.jpg");
 try{foreach(var frac in new[]{.62,.56,.4,.2,.84}){
 SlicePath(f,tmp,tape.seconds*frac);if(!File.Exists(tmp))continue;
 using(var b=new Bitmap(tmp)){
 var l=Locate(b);string[] pair=l!=null?await NewNames(b,l):BoardFrame(b)?await Names(b):null;
 if(pair!=null){if(pair[0]!="")tape.hero=pair[0];if(pair[1]!="")tape.map=pair[1];if(tape.hero!=""&&tape.map!="")break;}}}}
 finally{if(File.Exists(tmp))File.Delete(tmp);}}}
 SaveData(path,tape);}
 tape.ownLabel=File.Exists(f+".labels.json");var sidecar=tape.ownLabel?f+".labels.json":Path.Combine(dir,"对局.json");
 if(File.Exists(sidecar))try{
  var data=LoadData<Row>(sidecar);
  if(tape.ownLabel||data.hero!="")tape.hero=data.hero;if(tape.ownLabel||data.map!="")tape.map=data.map;
  tape.queue=data.queue;tape.rule=data.rule;
 }catch{}
 string review=Path.Combine(cache,id+".review.json");if(File.Exists(review)){try{var r=LoadData<Row>(review);tape.hero=r.hero;tape.map=r.map;tape.queue=r.queue;tape.rule=r.rule;tape.ownLabel=true;}catch{}}
 if(!tape.ownLabel&&tape.kind=="高光"&&File.Exists(Path.Combine(dir,"事件.json"))){try{var multi=LoadData<List<EventItem>>(Path.Combine(dir,"事件.json"));if(multi.Count>0&&multi.Last().Item1>2400){tape.ownLabel=true;tape.hero=tape.map=tape.queue=tape.rule="";}}catch{}}return tape;}
class EventItem{public double Item1{get;set;}public string Item2{get;set;}}
bool scanning,again;
static string PathKey(string s){ulong h=14695981039346656037UL;foreach(char c in s.ToUpperInvariant())h=unchecked((h^c)*1099511628211UL);return h.ToString("x");}
async void Scan(){
 if(!ready||panelSuspended||shutting)return;if(scanning){again=true;return;}scanning=true;
 try{Directory.CreateDirectory(cache);
 var files=await Task.Run(()=>MovieFiles());
 var found=new List<Tape>();int failed=0;
 foreach(string f in files){
 if(shutting||!ready||panelSuspended)return;if((starting||ending||movie!=null)&&Path.GetDirectoryName(f)==currentFolder)continue;
 try{
 var fi=new FileInfo(f);if(fi.Length<100||(fi.Attributes&FileAttributes.ReparsePoint)!=0)continue;
 string id="v3-"+fi.LastWriteTimeUtc.Ticks.ToString("x")+"-"+fi.Length.ToString("x")+"-"+PathKey(fi.FullName);
 var tape=await Task.Run(()=>ScanMovie(f,id,found.Count<12));
 int index=videoRoots.FindIndex(x=>string.Equals(x,Path.GetDirectoryName(Path.GetDirectoryName(f)),StringComparison.OrdinalIgnoreCase));
 if(index<0)continue;
 tape.uri="https://"+MediaHost(index)+"/"+Uri.EscapeDataString(tape.folder)+"/"+Uri.EscapeDataString(Path.GetFileName(f));
tape.favorite=HasFavorite(f); paths[id]=f;found.Add(tape);
 }catch{failed++;}}
 tapes=found;Push("tapes",tapes);if(failed>0)Push("warn",failed+" 个视频暂时不能读取，原文件未改动。");
 }catch(Exception e){Error(e);}finally{scanning=false;if(again&&!shutting){again=false;Scan();}}}
void OpenFolder(string path){Directory.CreateDirectory(path);System.Diagnostics.Process.Start("explorer.exe",Quote(path));}

[ComImport,Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]class ShellOps{}
[ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface FileOps{
 void Advise();void Unadvise();void SetOperationFlags(uint flags);
 void ProgressMessage();void ProgressDialog();void SetProperties();void Owner();void Apply();void ApplyAll();void Rename();void RenameAll();void Move();void MoveAll();void Copy();void CopyAll();
 void DeleteItem(IntPtr item,IntPtr sink);
 void DeleteItems();void NewItem();void PerformOperations();void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool value);
}
[DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IntPtr item);
[StructLayout(LayoutKind.Sequential)]struct BinInfo{public int size;public long bytes,count;}
[DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="SHQueryRecycleBinW",ExactSpelling=true)]
static extern int QueryBin(string path,ref BinInfo info);
static void Recycle(string file){
 string drive=Path.GetPathRoot(file);
 var stat=new BinInfo{size=Marshal.SizeOf(typeof(BinInfo))};
 if(new DriveInfo(drive).DriveType!=DriveType.Fixed||QueryBin(drive,ref stat)<0)throw new Exception("该磁盘的回收站不可用，未执行删除");
 var iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");IntPtr item;
 Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(file,IntPtr.Zero,ref iid,out item));
 var op=(FileOps)new ShellOps();
 try{
 op.SetOperationFlags(0x80000|0x100000|0x40|0x614);
 op.DeleteItem(item,IntPtr.Zero);op.PerformOperations();bool abort;op.GetAnyOperationsAborted(out abort);
 if(abort||File.Exists(file))throw new IOException("回收站未接收此录像，已取消");
 }finally{Marshal.ReleaseComObject(op);Marshal.Release(item);}
}
bool recycling;
async Task RemoveVideo(string id){
 if(recycling||starting||ending||inProgress.Contains(id))throw new Exception("文件处理中，请稍后重试");
 string f;var tape=tapes.FirstOrDefault(t=>t.id==id);
 if(tape==null||!paths.TryGetValue(id,out f))throw new Exception("无法定位录像，请刷新列表");
 var fi=new FileInfo(f);var dir=fi.Directory;
 if(!fi.Exists||fi.Length!=tape.size||fi.Name!=tape.title+".mp4"||fi.LastWriteTimeUtc.Ticks.ToString("x")!=id.Split('-')[1]||
 dir.Name!=tape.folder||!videoRoots.Contains(dir.Parent.FullName,StringComparer.OrdinalIgnoreCase)||
 ((fi.Attributes|dir.Attributes|dir.Parent.Attributes)&FileAttributes.ReparsePoint)!=0||dir.FullName==currentFolder&&movie!=null)throw new Exception("录像已变化或仍在录制，请刷新后再试");
 if(HasFavorite(f))throw new Exception("请先取消收藏再删除");
 recycling=true;
 try{
 var task=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
 var thread=new System.Threading.Thread(()=>{try{Recycle(f);task.TrySetResult(true);}catch(Exception e){task.TrySetException(e);}}){IsBackground=true};
 thread.SetApartmentState(System.Threading.ApartmentState.STA);thread.Start();await task.Task;
 paths.Remove(id);tapes.RemoveAll(t=>t.id==id);
 Push("removed",id);Push("tapes",tapes);Scan();
 }finally{recycling=false;}
}


class Msg{
 public string cmd{get;set;}public string id{get;set;}public string[] ids{get;set;}public bool enabled{get;set;}
 public Options opt{get;set;} public Row row{get;set;}public double start{get;set;}public double end{get;set;}}
void SaveRow(Row row){
 DateTime dt;if(!DateTime.TryParse(row.time,out dt)||row.nums==null||row.nums.Length!=6||!titles.Contains(row.result)||row.result=="")throw new Exception("请检查时间、结果与六项数据。");
 row.time=Stamp(dt);
 for(int i=0;i<6;i++){string t=row.nums[i];if(string.IsNullOrEmpty(t))continue;int n;if(!int.TryParse(t,out n)||n<0||n>(i<3?999:999999))throw new Exception("请检查"+fields[i]);row.nums[i]=n.ToString();}
 row.edited=true;changes[row.time]=row;SaveData(corrections,changes);RefreshList();Push("saved","已保存到本地战绩");}
static string Csv(string s){
 s=s??"";if(s.TrimStart().IndexOfAny(new[]{'=','+','-','@'})==0)s="'"+s;
 return "\""+s.Replace("\"","\"\"")+"\"";}
void ExportRows(string[] ids){
 var items=Rows().Where(r=>ids.Contains(r.time)).ToList();if(items.Count==0)return;
 using(var dlg=new SaveFileDialog{Filter="CSV|*.csv",FileName=Ui("守望战绩-","鬥陣戰績-","WatchLog-")+DateTime.Now.ToString("yyyyMMdd-HHmm")+".csv"}){
 if(dlg.ShowDialog(this)!=DialogResult.OK)return;
 var lines=items.Select(r=>string.Join(",",new[]{r.time,r.result,r.hero,r.map}.Concat(r.nums).Concat(new[]{r.rank,r.memo,r.queue,r.rule}).Select(Csv)));
 File.WriteAllLines(dlg.FileName,new[]{"时间,结果,英雄,地图,消灭,助攻,死亡,伤害,治疗,减伤,段位与变化,备注,对局模式,地图玩法"}.Concat(lines),System.Text.Encoding.UTF8);
 Push("toast","已导出 "+items.Count+" 场战绩");}}
static bool valid(Options o){return o!=null&&o.excluded!=null&&o.rules!=null&&o.rules.All(p=>eventNames.Contains(p.Key)&&p.Value!=null&&p.Value.pre>=0&&p.Value.pre<=90&&p.Value.post>=1&&p.Value.post<=60)&&o.gain>=0&&o.gain<=200&&o.limit>=5&&o.limit<=5000&&o.key>=6&&o.key<=11&&new[]{"h264","hevc","av1"}.Contains(o.codec)&&new[]{"自动","窗口","屏幕"}.Contains(o.grab)&&o.input!=null&&o.output!=null&&new[]{"","zh-Hans","zh-Hant","en-US"}.Contains(o.lang)&&new[]{720,1080,1440,2160}.Contains(o.height)&&new[]{24,30,60,90,120}.Contains(o.fps)&&o.mbps>=4&&o.mbps<=80&&o.before>=5&&o.before<=90&&o.after>=3&&o.after<=30;}
async void HandleMessage(object sender,CoreWebView2WebMessageReceivedEventArgs ev){
 if(!ev.Source.StartsWith("https://ui.watchlog.local/")||shutting)return;
 try{
 var m=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Msg>(ev.WebMessageAsJson);
 if(new[]{"videos","reveal","location","defaultFolder","image","files","export"}.Contains(m.cmd)&&GameActive())return;
  switch(m.cmd){

 case "previewFrame":if(paused)throw new Exception("请先恢复识别");previewUntil=DateTime.Now.AddSeconds(45);thumbData="";Push("toast","切回游戏后自动获取一帧，45 秒内有效");break;
 case "devices":Push("devices",await Task.Run(()=>new{output=DeviceNames(0),input=DeviceNames(1)}));break;
 case "meter":if(!meterBusy&&opt.mic&&!GameActive()){meterBusy=true;try{Push("meter",await Task.Run(()=>Meter(opt.input,opt.gain)));}catch{Push("meter",-1);}finally{meterBusy=false;}}break;
 case "favorite":{if(ending)throw new Exception("正在保存录像，请稍后收藏");
 string path;if(!paths.TryGetValue(m.id,out path)||!File.Exists(path))break;
 if(!HasFavorite(path))Write(path+".keep","1");else File.Delete(path+".keep");
 var t=tapes.First(x=>x.id==m.id);t.favorite=HasFavorite(path);Push("tapes",tapes);Push("toast",t.favorite?"已收藏，清理时保护":"已取消收藏");break;}
 case "history":if(playing||paused)throw new Exception("请在非对局期间恢复识别再导入");
 historyUntil=m.enabled?DateTime.Now.AddMinutes(3):DateTime.MinValue;lastPerf=DateTime.MinValue;Push("toast",m.enabled?"请切到游戏历史列表，三分钟内暂停自动开局":"已恢复对局识别");break;
 case "clearDrafts":historyDrafts.Clear();lastPerf=DateTime.MinValue;break;
 case "probe":{
 if(playing||movie!=null||GameActive()){Push("probe","请在游戏外空闲时测试编码");break;}
 if(probeBusy)break;probeBusy=true;var config=opt;string available=await Task.Run(()=>{foreach(string v in new[]{"nvenc","amf","qsv"})try{
 RunFF("-loglevel error -f lavfi -i color=s="+(config.height*16/9)+"x"+config.height+":r="+config.fps+" -frames:v 3 -c:v "+config.codec+"_"+v+" -f null -");
 return config.codec+" · "+v+" · "+config.height+"p 可用";}catch{}return "当前编码规格不可用，请降低分辨率或切换 H.264";});
 probeBusy=false;Push("probe",available);break;}

 case "recycle":await RemoveVideo(m.id);break;
 case "film":await Film(m.id);break;
 case "language":
 if(m.id=="en"||m.id=="zh-CN"||m.id=="zh-TW"){
  if(uiLocale!=m.id){uiLocale=m.id;try{File.WriteAllText(Path.Combine(root,"ui-language.txt"),uiLocale);}catch(IOException){}catch(UnauthorizedAccessException){}}
  Text="WatchLog 2.9.2    /    "+Ui("守望战绩","鬥陣特攻戰績","Overwatch Stats");
  Pulse();
 }
 break;
 case "ready":ready=true;lastPulse="";RefreshList();Pulse();Scan();if(InBackground)WatchVisibility();break;
 case "pause":Pause();break;
 case "scan":Scan();break;
 case "videos":OpenFolder(videos);break;
 case "location":SelectFolder(false);break;
 case "defaultFolder":SelectFolder(true);break;
 case "files":OpenFolder(root);break;
 case "reveal":System.Diagnostics.Process.Start("explorer.exe","/select,"+Quote(paths[m.id]));break;
 case "record":ToggleRecord(m.enabled);break;
 case "options":if(!valid(m.opt))throw new Exception("设置超出范围");if((movie!=null||starting)&&(m.opt.mic!=opt.mic||m.opt.audio!=opt.audio||m.opt.system!=opt.system||m.opt.gain!=opt.gain||m.opt.input!=opt.input||m.opt.output!=opt.output)){lastPulse="";Pulse();throw new Exception("录制中无法切换音频");}SaveData(prefs,m.opt);if(m.opt.key!=opt.key)KeyState(false);opt=m.opt;Push("toast","设置已保存"+(movie!=null?"，画质将在下次开录时生效":""));break;
 case "save":SaveRow(m.row);break;
 case "export":ExportRows(m.ids);break;
 case "restore":changes.Remove(m.id);SaveData(corrections,changes);RefreshList();Push("saved","已撤销校对或补录");break;
 case "image":await ImportBoard();break;
 case "mark":if(movie!=null&&movie.Clips&&Policy(opt,"手动标记").enabled){FlagEvent("手动标记",DateTime.Now);Push("toast","已在时间线上标记高光");}break;
 case "clip":{
 var item=tapes.First(t=>t.id==m.id);string from=paths[m.id];double len=m.end-m.start;
 if(m.start<0||m.end>item.seconds+.3||len<.45)throw new Exception("请检查剪辑起止时间");
 if(Space()<1073741824L)throw new Exception("磁盘剩余不足 1 GB");
 var dst=Path.Combine(Path.GetDirectoryName(from),"剪辑_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".mp4");
 var ci=System.Globalization.CultureInfo.InvariantCulture;
 await Task.Run(()=>RunFF("-loglevel error -ss "+m.start.ToString("F3",ci)+" -i "+Quote(from)+" -t "+len.ToString("F3",ci)+" -c copy -movflags +faststart "+Quote(dst)));
 Push("cut","已保存剪辑，原片已保留");Scan();break;}
 case "tray":HideToTray();break;
 case "quit":exiting=true;Close();break;
 }
 Pulse();
 }catch(Exception e){Error(e);}}
async Task ImportBoard(){
 using(var d=new OpenFileDialog{Filter=Ui("记分板截图","計分板截圖","Scoreboard screenshot")+"|*.png;*.jpg;*.jpeg;*.bmp"}){
 if(d.ShowDialog(this)!=DialogResult.OK)return;
 string path=d.FileName;
 var row=await Task.Run(async delegate{using(var b=new Bitmap(path)){
 var l=Locate(b);if(l==null&&!BoardFrame(b))throw new Exception("未识别到记分板，请使用完整截图。");
 var pair=l!=null?await NewNames(b,l):await Names(b);var stats=l!=null?NewBoard(b,l):Board(b);
 return new Row{time=Stamp(File.GetLastWriteTime(path)),hero=pair[0],map=pair[1],nums=stats??new string[6]};}});
 Push("draft",row);}}





[DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
[DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
bool hotkey=false;
void KeyState(bool on){
 if(on&&!hotkey)hotkey=RegisterHotKey(Handle,27,0x4000,(uint)(111+opt.key));
 else if(!on&&hotkey){UnregisterHotKey(Handle,27);hotkey=false;}}
protected override void WndProc(ref Message m){if(m.Msg==0xFF)DeviceTab(m.LParam);
 if(m.Msg==0x312&&m.WParam.ToInt32()==27&&movie!=null&&movie.Clips&&Policy(opt,"手动标记").enabled&&!paused){
 FlagEvent("手动标记",DateTime.Now);Push("toast","已在时间线上标记高光");}
 base.WndProc(ref m);}
HashSet<string> inProgress=new HashSet<string>();
async Task Film(string id){
 if(!paths.ContainsKey(id)||inProgress.Contains(id))return;
 inProgress.Add(id);
 try{
 string path=paths[id];var info=tapes.First(t=>t.id==id);var frames=new List<string>();
 for(int n=0;n<9&&!shutting&&ready&&!panelSuspended;n++){
 double time=(n+.5)/9*info.seconds;
 var dst=Path.Combine(cache,id+"-f"+n+".jpg");
 if(!File.Exists(dst))await Task.Run(()=>RunFF("-loglevel error -threads 2 -ss "+time.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+" -i "+Quote(path)+" -vf scale=192:108 -frames:v 1 -q:v 5 -y "+Quote(dst)));
 if(File.Exists(dst))frames.Add("https://cache.watchlog.local/"+id+"-f"+n+".jpg");}
 if(!shutting&&ready&&frames.Count==9)Push("film",new{id=id,frames=frames});
 }finally{inProgress.Remove(id);}}


WebView2 web=new WebView2();
NotifyIcon tray=new NotifyIcon();
Timer update=new Timer{Interval=900};
bool ready,exiting,compactBoot;
string lastTrayText="";
string configFlag=Path.Combine(root,"录像设置.txt");
static string ReadUiLocale(){
 try{var s=File.ReadAllText(Path.Combine(root,"ui-language.txt")).Trim();if(s=="en"||s=="zh-CN"||s=="zh-TW")return s;}catch{}
 var c=System.Globalization.CultureInfo.CurrentUICulture.Name;
 return c.StartsWith("zh")?(c=="zh-CN"||c=="zh-SG"?"zh-CN":"zh-TW"):"en";
}
string uiLocale=ReadUiLocale();
string Ui(string cn,string tw,string en){return uiLocale=="en"?en:uiLocale=="zh-TW"?tw:cn;}
string TrayStatus(){
 if(paused)return Ui("已暂停","已暫停","Paused");
 if(ending)return Ui("正在保存","正在儲存","Saving");
 if(starting)return Ui("正在开录","正在啟動","Starting");
 if(movie!=null)return Ui("正在录制","錄影中","Recording");
 if(playing)return Ui("正在对局","對戰中","In match");
 return Ui("等待游戏","等待遊戲","Waiting for game");
}

string lastPulse="";
void Push(string key,object data){
 if(!ready||IsDisposed||web==null||panelSuspended||web.CoreWebView2==null)return;
 web.CoreWebView2.PostWebMessageAsJson(Json(new{key=key,data=data}));}
void Error(Exception ex){Push("warn",ex.Message);}
void Pulse(){
 if(shutting)return;
 KeyState(movie!=null&&movie.Clips&&Policy(opt,"手动标记").enabled&&!paused);
 if(tray.Visible){string text="WatchLog 2.9.2 · "+(state.Text.StartsWith("抓屏全黑")?state.Text:paused?"已暂停":ending?"正在保存":starting?"正在开录":movie!=null?"正在录制":playing?"正在对局":state.Text)+(recordEnabled?" · 自动录像已开":" · 仅记战绩");if(uiLocale!="zh-CN")text="WatchLog 2.9.2 · "+TrayStatus()+(recordEnabled?Ui(""," · 自動錄影"," · Auto-record") :Ui(""," · 僅記戰績"," · Stats only"));if(lastTrayText!=text){lastTrayText=text;tray.Text=text;}}
 if(!ready||InBackground||panelSuspended)return;if(thumbData!=""){Push("previewFrame",thumbData);thumbData="";}var data=new{perf=Performance(),videos,defaultPath=defaultVideos,queue,rule,statsTime=recent==null?"":statsAt.ToString("HH:mm:ss"),captureNote,artUrls=localArt.Value.urls,hotkey,playing,paused,starting,ending,recordEnabled,recording=movie!=null,live=state.Text,msg=note.Text,info=recording.Text,hero,map,rank,stats=recent,started=playing?Stamp(started):"",free=Space()/1048576,options=opt,heroes=heroList,maps=mapList,hasEncoder=File.Exists(ffmpeg),hasTool=File.Exists(ffmpeg)};
 string sig=Json(new{key="state",data=data});
 if(sig!=lastPulse&&web!=null&&web.CoreWebView2!=null){web.CoreWebView2.PostWebMessageAsJson(sig);lastPulse=sig;}}
void Pause(){
 if(!paused){if(pending>0)Commit(DateTime.Now);Abandon();}
 session++;paused=!paused;if(paused){timer.Stop();StopTab();if(!busy)ReleaseFrame();}else{Cadence(250);timer.Start();}state.Text=paused?"已暂停":"等待游戏";note.Text="";Pulse();}
void ToggleRecord(bool enabled){
 if(enabled==recordEnabled)return;
 recordEnabled=enabled;attempted=false;Write(configFlag,enabled?"on":"off");
 if(!enabled){if(movie!=null)videoJob=EndMovie();else recording.Text="已关闭录像";}
 else recording.Text="已开启自动录像";
 Push("toast",enabled?"已开启自动录像":"已关闭录像，战绩记录不受影响");}
void Display(string[] a){}

// Keep capture and recording independent from the browser lifetime.
bool loadingPanel,freeingPanel,panelSuspended;
int viewGeneration;
bool InBackground{get{return !Visible||WindowState==FormWindowState.Minimized;}}
void HideToTray(){tray.Visible=true;Hide();WatchVisibility();Pulse();}
void RestoreApp(){if(GameActive()||shutting)return;compactBoot=false;ShowInTaskbar=true;Opacity=1;Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;tray.Visible=false;WatchVisibility();}
async void WatchVisibility(){
 int version=++viewGeneration;
 if(shutting)return;
 if(!InBackground){
 if(loadingPanel||freeingPanel)return;
 if(web==null)await AttachPanel();
 else if(panelSuspended){web.CoreWebView2.Resume();panelSuspended=false;web.Visible=true;lastPulse="";Pulse();RefreshList();Scan();}
 return;}
 await Task.Delay(1600);
 if(version!=viewGeneration||!InBackground||shutting||loadingPanel||freeingPanel||!ready||web==null)return;
 freeingPanel=true;
 try{
 // Do not discard pending form fields, editing positions or a file export.
 var core=web.CoreWebView2;
 string protect=await core.ExecuteScriptAsync("(function(){let v=document.querySelector('video'); if(v)v.pause(); return !!editing||!!v||pendingCut})()");
 if(!InBackground||shutting||version!=viewGeneration)return;
 if(protect!="false"){
 web.Visible=false;panelSuspended=await core.TrySuspendAsync();
 if(!panelSuspended)web.Visible=true;
 return;}
 ready=false;lastPulse="";
 core.WebMessageReceived-=HandleMessage;
 var old=web;web=null;Controls.Remove(old);old.Dispose();
 tapes.Clear();paths.Clear();
 }catch(Exception){if(web!=null&&!web.IsDisposed)web.Visible=true;}
 finally{freeingPanel=false;if(!shutting&&!InBackground&&(web==null||panelSuspended))WatchVisibility();}
}
async Task AttachPanel(){
 if(loadingPanel||shutting||compactBoot)return;
 loadingPanel=true;
 try{
 if(web==null){web=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};Controls.Add(web);}
 var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WatchLog","View2"));
 if(shutting)return;
 await web.EnsureCoreWebView2Async(env);if(shutting)return;
 var c=web.CoreWebView2;web.ZoomFactor=0.92;
 c.Settings.AreDefaultContextMenusEnabled=false;c.Settings.AreDevToolsEnabled=false;c.Settings.IsStatusBarEnabled=false;c.Settings.AreBrowserAcceleratorKeysEnabled=false;
 c.Settings.IsZoomControlEnabled=false;
 c.SetVirtualHostNameToFolderMapping("ui.watchlog.local",Path.Combine(root,"web24"),CoreWebView2HostResourceAccessKind.Deny);
 MapFolders(c);
 if(localArt.Value.folder!=null)c.SetVirtualHostNameToFolderMapping("art.watchlog.local",localArt.Value.folder,CoreWebView2HostResourceAccessKind.DenyCors);
 c.SetVirtualHostNameToFolderMapping("cache.watchlog.local",cache,CoreWebView2HostResourceAccessKind.Allow);
 c.NavigationStarting+=(s,e)=>{e.Cancel=!e.Uri.StartsWith("https://ui.watchlog.local/");};
 c.NewWindowRequested+=(s,e)=>{e.Handled=true;};c.WebMessageReceived+=HandleMessage;
 c.Navigate("https://ui.watchlog.local/index.html");
 }catch(Exception ex){if(!shutting){if(web!=null)web.Dispose();web=null;note.Text=ex.Message;HideToTray();}}
 finally{loadingPanel=false;}
}


[DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int v,int size);
static bool GameActive(){
 try{int pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
  using(var proc=System.Diagnostics.Process.GetProcessById(pid))return proc.ProcessName.Equals("Overwatch",StringComparison.OrdinalIgnoreCase);}
 catch{return false;}}
WatchLog(){
 try{opt=LoadData<Options>(prefs);compactBoot=opt!=null&&opt.compact;}catch{compactBoot=false;}
 if(GameActive()||Environment.GetCommandLineArgs().Contains("--tray"))compactBoot=true;
 if(compactBoot){Opacity=0;ShowInTaskbar=false;}
 Text="WatchLog 2.9.2    /    守望战绩";BackColor=Color.FromArgb(14,16,21);StartPosition=FormStartPosition.CenterScreen;
 AutoScaleMode=AutoScaleMode.None;var bounds=Screen.PrimaryScreen.WorkingArea;
 int w=Math.Min(bounds.Width-38,1440),h=Math.Min(bounds.Height-52,920);
 ClientSize=new Size(w,h);MinimumSize=new Size(Math.Min(925,w),Math.Min(625,h));MaximizeBox=true;
 Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
 tray.Icon=Icon;tray.Text="WatchLog 2.9.2 · 守望战绩";tray.DoubleClick+=(s,e)=>RestoreApp();
 var menu=new ContextMenuStrip();
 var statusLine=menu.Items.Add("待机");statusLine.Enabled=false;menu.Items.Add(new ToolStripSeparator());
 menu.Items.Add("打开 WatchLog",null,(s,e)=>RestoreApp());
 var action=menu.Items.Add("暂停记录",null,(s,e)=>Pause());
 var recordingSwitch=menu.Items.Add("自动录像",null,(s,e)=>{try{ToggleRecord(!recordEnabled);Pulse();}catch{note.Text="无法写入录像设置，请检查文件夹权限。";}});
 menu.Items.Add("打开录像文件夹",null,(s,e)=>{try{OpenFolder(videos);}catch{RestoreApp();}});
 menu.Items.Add(new ToolStripSeparator());
 menu.Items.Add("退出",null,(s,e)=>{exiting=true;Close();});
 menu.Opening+=(s,e)=>{Pulse();statusLine.Text=lastTrayText;
 menu.Items[2].Text=Ui("打开 WatchLog","開啟 WatchLog","Open WatchLog");
 action.Text=paused?Ui("继续记录","繼續記錄","Resume tracking"):Ui("暂停记录","暫停記錄","Pause tracking");
 menu.Items[5].Text=Ui("打开录像文件夹","開啟錄影資料夾","Open recordings folder");
 menu.Items[7].Text=Ui("退出","結束","Exit");
 recordingSwitch.Text=recordEnabled?Ui("关闭自动录像","關閉自動錄影","Disable auto-record"):Ui("开启自动录像","開啟自動錄影","Enable auto-record");};
 tray.ContextMenuStrip=menu;
 web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;Controls.Add(web);
 state.Text="等待游戏";
 Resize+=(s,e)=>{if(WindowState==FormWindowState.Minimized||panelSuspended||web==null||freeingPanel)WatchVisibility();};Shown+=Boot;FormClosed+=(s,e)=>{tabPoll.Dispose();update.Stop();KeyState(false);tray.Dispose();};
 FormClosing+=(s,e)=>{if(opt.tray&&!exiting&&!shutting){e.Cancel=true;HideToTray();return;}ClosingApp(s,e);};}
async void Boot(object sender,EventArgs ev){
 try{
 int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
gpu=GraphicsName(); Directory.CreateDirectory(cache);Directory.CreateDirectory(defaultVideos);LoadLocations();ReadAbilities();
 opt=LoadData<Options>(prefs);if(!valid(opt))opt=new Options();changes=LoadData<Dictionary<string,Row>>(corrections);
 recordEnabled=!File.Exists(configFlag)||File.ReadAllText(configFlag).Trim()=="on";
 CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(root,"lib"));
if(GameActive())compactBoot=true; if(compactBoot){Controls.Remove(web);web.Dispose();web=null;HideToTray();RefreshList();Pulse();}else await AttachPanel();if(shutting)return;
 update.Tick+=(s,e)=>Pulse();update.Start();

 if(!paused&&GameActive()&&readerWarmup==null)readerWarmup=Task.Run(()=>WarmReader());
 timer.Tick+=Tick;timer.Start();if(Environment.GetCommandLineArgs().Contains("--paused"))Pause();
 await templateJob.Value;

 }catch(Exception e){

try{Write(Path.Combine(root,"启动错误.txt"),e.Message);}catch{}exiting=true;Close();

 }}






}
