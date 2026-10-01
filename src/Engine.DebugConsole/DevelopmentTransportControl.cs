using System.Text;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

/// <summary>Actual hostile stdio children used only by the bounded transport acceptance probe.</summary>
internal static class DevelopmentTransportControl
{
    internal static int Run(string[] args)
    {
        string kind=args[Array.IndexOf(args,"--development-transport-control")+1];using Stream output=Console.OpenStandardOutput();
        byte[] bytes=kind switch
        {
            "malformed"=>Encoding.UTF8.GetBytes("{invalid}\n"),
            "duplicate"=>Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"schemaVersion\":1}\n"),
            "unknown"=>Encoding.UTF8.GetBytes("{\"unknown\":1}\n"),
            "utf8"=>[0xff,0x0a],
            "partial"=>Encoding.UTF8.GetBytes("{\"schemaVersion\":"),
            "oversize"=>Enumerable.Repeat((byte)' ',DevelopmentFormat.MaximumBytes+1).Append((byte)'\n').ToArray(),
            "eof"=>[],
            "timeout"=>[],
            _=>throw new GameException("DEV_TRANSPORT_CONTROL")
        };
        output.Write(bytes);output.Flush();if(kind=="timeout")Thread.Sleep(60000);return 0;
    }
}
