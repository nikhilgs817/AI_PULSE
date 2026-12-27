using System.Diagnostics;using System.Text.Json;using Avalonia;using Avalonia.Controls;using Avalonia.Controls.ApplicationLifetimes;using Avalonia.Media;using Avalonia.Media.Imaging;using Avalonia.Threading;using AiPulse;using SkiaSharp;
class A:Application{public override void Initialize()=>Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
 public override void OnFrameworkInitializationCompleted(){base.OnFrameworkInitializationCompleted();Dispatcher.UIThread.Post(async()=>{try{await P.Go();}catch(Exception e){Console.WriteLine(e);}finally{Environment.Exit(0);}});}}
class Desk:Control{public override void Render(DrawingContext c){c.FillRectangle(Brush.Parse("#f7f7f4"),new(Bounds.Size));var f=new Typeface("Segoe UI");
 for(int i=0;i<60;i++)c.DrawText(new FormattedText($"{i+1}.  Meeting notes: the plan for the garden shop, page {i+1}, with the open points for Tuesday and the order of work",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,f,15,Brush.Parse("#26303c")),new(24,14+i*25));
 double w=Bounds.Width;c.FillRectangle(Brush.Parse("#1b1f2a"),new(w*.62,0,w*.38,520));string[] code=["def forecast(series, weeks):","    model = Trend(series)","    for week in range(weeks):","        yield model.next(week)","","result = forecast(orders, 6)","print(result.summary())"];
 for(int i=0;i<20;i++)c.DrawText(new FormattedText(code[i%7],System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Consolas"),16,Brush.Parse(new[]{"#7fc8ff","#e8be6c","#d4d8e0","#9adf9c"}[i%4])),new(w*.62+22,16+i*25));
 c.DrawEllipse(Brush.Parse("#e5533d"),null,new(w-150,70),60,60);c.DrawEllipse(Brush.Parse("#2f7df6"),null,new(w-290,130),50,50);c.DrawEllipse(Brush.Parse("#f4b72a"),null,new(w-60,170),40,40);}}
class P{static string o="";static string[] a=[];
[STAThread]static void Main(string[] x){a=x;o=x[0];AppBuilder.Configure<A>().UsePlatformDetect().StartWithClassicDesktopLifetime([],ShutdownMode.OnExplicitShutdown);}
static SKBitmap Glass(GlassWindow g){var v=(Control)g.Content!;using var t=new RenderTargetBitmap(PixelSize.FromSize(v.Bounds.Size,1),new(96,96));t.Render(v);using var m=new MemoryStream();t.Save(m);m.Position=0;return SKBitmap.Decode(m);}
static void Save(SKBitmap b,string n,int q=0){using var f=File.Create(Path.Combine(o,n));b.Encode(f,q==0?SKEncodedImageFormat.Png:SKEncodedImageFormat.Jpeg,q==0?90:q);}
internal static async Task Go(){
 var j=JsonDocument.Parse(await new HttpClient().GetStringAsync("http://127.0.0.1:11477/api/now")).RootElement;
 var desk=new Window{Title="Glass test",WindowDecorations=WindowDecorations.None,ShowInTaskbar=false,Topmost=true,Content=new Desk(),WindowStartupLocation=WindowStartupLocation.Manual,Width=1500,Height=860};
 desk.Show();var all=desk.Screens.All.OrderByDescending(s=>s.WorkingArea.Width).First();var wa=all.WorkingArea;desk.Position=new(wa.X+(wa.Width-1500)/2,wa.Y+(wa.Height-860)/2);await Task.Delay(600);
 var area=new PixelRect(desk.Position,new PixelSize(1500,860));Console.WriteLine($"screen {wa} scale {all.Scaling}");
 var still=new[]{(0,false,false),(60,false,false),(100,false,false),(60,true,false),(100,true,false),(60,true,true)};
 GlassWindow? w=null;
 foreach(var (see,right,open) in still){var ch=new GlassChoice{See=see,X=area.X+(right?area.Width-500:60),Y=area.Y+60};w=new GlassWindow(()=>Task.FromResult(j),ch,()=>{},()=>{});w.Show();await Task.Delay(900);if(open)foreach(var part in new[]{"Show the loaded","How the glass"}){Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Button>().First(b=>(Avalonia.Automation.AutomationProperties.GetName(b)??"").StartsWith(part)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));await Task.Delay(200);}await Task.Delay(300);
  using var s=ScreenBehind.Take(area)!;using var g=Glass(w);using(var c=new SKCanvas(s))c.DrawBitmap(g,w.Position.X-area.X,w.Position.Y-area.Y);
  using var cut=new SKBitmap(560,open?295:220);using(var c=new SKCanvas(cut))c.DrawBitmap(s,-(w.Position.X-area.X-49),-(w.Position.Y-area.Y-46));Save(cut,$"still-{see}-{(right?"dark":"light")}{(open?"-open":"")}.png");Console.WriteLine($"{see} behind={w.Behind!=null} light={w.Behind?.Light:0.00} area {area} at {w.Position} size {w.Bounds.Size} here {w.Here} asked {ch.X},{ch.Y}");w.Close();await Task.Delay(150);}
 // what one look costs
 var sw=Stopwatch.StartNew();for(int i=0;i<30;i++)using(ScreenBehind.Take(new(area.X,area.Y,560,220))!){}Console.WriteLine($"look {sw.Elapsed.TotalMilliseconds/30:0.0} ms");
 // the move, with a picture of the demo dashboard in the place of its window
 using var pic=new Bitmap(a[1]);var place=new PixelRect(area.X+80,area.Y+50,1280,760);
 var page=new Window{Title="Glass page",WindowDecorations=WindowDecorations.None,ShowInTaskbar=false,Topmost=true,Width=1280,Height=760,WindowStartupLocation=WindowStartupLocation.Manual,Content=new Image{Source=pic,Stretch=Stretch.UniformToFill}};
 page.Show();page.Position=place.Position;await Task.Delay(500);var shot=DashboardPicture.Take(place)!;
 var film=new List<(double,SKBitmap)>();bool on=true;var clock=Stopwatch.StartNew();
 var th=new Thread(()=>{while(on){var t=clock.Elapsed.TotalMilliseconds;var b=ScreenBehind.Take(area);if(b!=null){var small=b.Resize(new SKImageInfo(1000,573),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));b.Dispose();lock(film)film.Add((t,small));}Thread.Sleep(8);}});th.Start();
 await Task.Delay(400);w=new GlassWindow(()=>Task.FromResult(j),new GlassChoice{X=area.X+980,Y=area.Y+90},()=>{},()=>{}){Near=place};w.Hidden(true);w.Show();await w.Read();await w.Settle();
 var t0=clock.Elapsed.TotalMilliseconds;double arrived=0;
 await GlassMove.Run(w,shot,true,async()=>{page.Hide();await Task.Delay(60);},()=>{w.Hidden(false);arrived=clock.Elapsed.TotalMilliseconds;return Task.CompletedTask;});
 Console.WriteLine($"small: start {t0:0} arrived {arrived:0} end {clock.Elapsed.TotalMilliseconds:0}");double rest=clock.Elapsed.TotalMilliseconds;await Task.Delay(900);using var words=Glass(w);
 double b0=clock.Elapsed.TotalMilliseconds;await GlassMove.Run(w,shot,false,()=>{w.Hidden(true);return Task.CompletedTask;},async()=>{page.Show();page.Position=place.Position;await Task.Delay(220);});
 Console.WriteLine($"back: start {b0:0} end {clock.Elapsed.TotalMilliseconds:0}");await Task.Delay(400);on=false;th.Join();
 // the same move once more, picture by picture, for a film without gaps
 {using var under=ScreenBehind.Take(area)!;page.Hide();await Task.Delay(300);using var free=ScreenBehind.Take(area)!;using var near=w.Words();var fog=GlassLens.Soften(free,area.Position,w.Now.Blur,1,0);int k=0;
 foreach(var back in new[]{false,true}){var st=new GlassMove.Stage(area,1,shot,w.Here,near,w.Now,back);st.Behind(fog);st.Measure(new(1500,860));st.Arrange(new(0,0,1500,860));
 void One(double at,double solid){st.Set(at,1);using var t=new RenderTargetBitmap(new PixelSize(1500,860),new(96,96));t.Render(st);using var m=new MemoryStream();t.Save(m);m.Position=0;using var top=SKBitmap.Decode(m);using var all=free.Copy();using(var c=new SKCanvas(all))c.DrawBitmap(top,0,0);Save(all,$"m{k++:000}.jpg",90);}
 for(int i=0;i<15;i++)One(back?1:0,1);for(int i=1;i<=14;i++)One(back?1-i/15.0:i/15.0,1);for(int i=0;i<(back?10:25);i++)One(back?0:1,1);}}
 // the window at rest is not in pictures of the screen, so it is laid over them here
 int n=0;using var log=new StreamWriter(Path.Combine(o,"film.txt"));foreach(var (t,b) in film){if(t>arrived&&t<b0+40)using(var c=new SKCanvas(b))c.DrawImage(SKImage.FromBitmap(words),SKRect.Create((w.Position.X-area.X)*2/3f,(w.Position.Y-area.Y)*2/3f,words.Width*2/3f,words.Height*2/3f),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));Save(b,$"f{n:000}.jpg",88);log.WriteLine($"{n} {t:0}");n++;}
 Console.WriteLine($"{n} frames, last part of the move {GlassMove.Rate:0} a second");
 void Sheet(string name,double from,double to){var part=film.Where(x=>x.Item1>=from&&x.Item1<=to).Take(20).ToList();using var sheet=new SKBitmap(4*400,5*229);using(var c=new SKCanvas(sheet))for(int i=0;i<part.Count;i++)c.DrawImage(SKImage.FromBitmap(part[i].Item2),SKRect.Create(i%4*400,i/4*229,398,227),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));Save(sheet,name,85);}
 Sheet("sheet-small.jpg",t0,arrived+260);Sheet("sheet-back.jpg",b0,b0+1200);
}}
