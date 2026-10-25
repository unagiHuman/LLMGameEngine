using System.Diagnostics;
string shaders=args.Length>0?Path.GetFullPath(args[0]):Path.Combine(AppContext.BaseDirectory,"shaders");
using var game=(GameBase)MiniGameEntry.Create();
using var view=new GameView(game,shaders,true);
var watch=Stopwatch.StartNew();double last=watch.Elapsed.TotalSeconds,accumulator=0;
bool pendingPrimary=false,pendingReset=false;
while(view.IsOpen)
{
    var input=view.Pump();if(!view.IsOpen)break;
    pendingPrimary|=input.primary;pendingReset|=input.reset;
    double now=watch.Elapsed.TotalSeconds;accumulator+=Math.Min(.1,now-last);last=now;
    while(accumulator>=1.0/64){game.Step(input.x,input.z,pendingPrimary,pendingReset);pendingPrimary=input.primary;pendingReset=input.reset;accumulator-=1.0/64;}
    view.Draw();Thread.Sleep(1);
}
Console.WriteLine(game.Inspect());
