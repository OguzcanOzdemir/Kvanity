// Draws a screen full of codes and photographs it with an imperfect 720p camera.
using Kvanity; using ZXing; using ZXing.Common; using ZXing.QrCode; using ZXing.QrCode.Internal;
public static class Sim {
  public static BitMatrix Qr(string t, ErrorCorrectionLevel e) => new QRCodeWriter().encode(t, BarcodeFormat.QR_CODE, 0, 0,
     new Dictionary<EncodeHintType, object>{{EncodeHintType.ERROR_CORRECTION,e},{EncodeHintType.MARGIN,4}});
  public static (int c,int r) Grid(int n,int w,int h){ (int,int) best=(1,1); double bs=0; for(int c=1;c<=n;c++){int r=(n+c-1)/c; double s=Math.Min(w/(double)c,h/(double)r); if(s>bs+0.01){bs=s;best=(c,r);} } return best; }
  public static byte[] Screen(IList<BitMatrix> qs,int w,int h){
    var s=new byte[w*h]; Array.Fill(s,(byte)255); var (c,r)=Grid(qs.Count,w,h); int cw=w/c,ch=h/r;
    for(int i=0;i<qs.Count;i++){var m=qs[i]; int k=Math.Max(1,Math.Min(cw,ch)/m.Width); int x0=i%c*cw+(cw-m.Width*k)/2,y0=i/c*ch+(ch-m.Width*k)/2;
      for(int y=0;y<m.Width*k;y++)for(int x=0;x<m.Width*k;x++) if(m[x/k,y/k]) s[(y0+y)*w+x0+x]=0;}
    return s; }
  // camera: screen fills `fill` of the picture width, rotated / keystoned, box+gauss blur, uneven light, noise
  public static byte[] Camera(byte[] s,int sw,int sh,int w,int h,double fill,double rotDeg,double key,double blur,double noise,Random rnd){
    var f=new float[w*h]; double sc=sw/(w*fill); double a=rotDeg*Math.PI/180,ca=Math.Cos(a),sa=Math.Sin(a);
    double jx=(rnd.NextDouble()-.5)*4,jy=(rnd.NextDouble()-.5)*4; const int q=4;
    Parallel.For(0,h,y=>{for(int x=0;x<w;x++){double sum=0;for(int j=0;j<q;j++)for(int i=0;i<q;i++){
       double u=x+(i+.5)/q-w/2.0+jx,v=y+(j+.5)/q-h/2.0+jy; double p=1+key*u/(w/2.0); double X=(u*ca+v*sa)*sc*p+sw/2.0,Y=(-u*sa+v*ca)*sc*p+sh/2.0;
       sum+= X<0||Y<0||X>=sw||Y>=sh?30: s[(int)Y*sw+(int)X]==0?28:215;} 
       f[y*w+x]=(float)(sum/(q*q)*(0.8+0.25*x/w));}});
    if(blur>0){int R=(int)Math.Ceiling(blur*3);var k=new float[2*R+1];float t=0;for(int i=-R;i<=R;i++)t+=k[i+R]=(float)Math.Exp(-i*i/(2*blur*blur));for(int i=0;i<k.Length;i++)k[i]/=t;
      var g=new float[w*h];Parallel.For(0,h,y=>{for(int x=0;x<w;x++){float z=0;for(int i=-R;i<=R;i++)z+=k[i+R]*f[y*w+Math.Clamp(x+i,0,w-1)];g[y*w+x]=z;}});
      Parallel.For(0,h,y=>{for(int x=0;x<w;x++){float z=0;for(int i=-R;i<=R;i++)z+=k[i+R]*g[Math.Clamp(y+i,0,h-1)*w+x];f[y*w+x]=z;}});}
    var o=new byte[w*h];for(int i=0;i<o.Length;i++){double n=(rnd.NextDouble()+rnd.NextDouble()+rnd.NextDouble()-1.5)*2*noise;o[i]=(byte)Math.Clamp(f[i]+n,0,255);}return o;}
}
