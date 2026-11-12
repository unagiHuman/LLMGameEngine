using System;
using System.IO;
using System.Threading;
if (args.Length != 6 || args[0] != "--dev-host") throw new Exception("FAKE_ARGS");
string output=args[2], control=args[3], state=args[4];
Directory.CreateDirectory(output);
if (state != "-" && !File.Exists(state)) throw new Exception("FAKE_STATE_MISSING");
string modePath=Path.Combine(AppContext.BaseDirectory,"mode.txt");
string mode=File.Exists(modePath)?File.ReadAllText(modePath):"";
if (mode == "load" && state != "-") { File.WriteAllText(Path.Combine(control,"failure.txt"),"GAME_DEV_STATE_INCOMPATIBLE: simulated invalid checkpoint"); return; }
if (mode == "draw") { File.WriteAllText(Path.Combine(control,"failure.txt"),"GAME_DEV_CANDIDATE_FAILED: simulated Present failure"); return; }
if (mode == "slow") Thread.Sleep(4000);
File.WriteAllText(Path.Combine(control,"ready.txt"),"{}");
while (true)
{
    string request=Path.Combine(control,"request.txt");
    if (!File.Exists(request)) { Thread.Sleep(10); continue; }
    string command=File.ReadAllText(request); File.Delete(request);
    if (command == "snapshot") File.WriteAllText(Path.Combine(control,"state.bin"),"fake state");
    else if (command == "capture") File.WriteAllText(File.ReadAllText(Path.Combine(control,"capture-path.txt")),"fake capture");
    else if (command != "resume" && command != "stop") throw new Exception("FAKE_COMMAND");
    string response=Path.Combine(control,"response.txt");File.WriteAllText(response+".tmp","OK");File.Move(response+".tmp",response,true);
    if (command == "stop") { if (mode == "bad-stop") Environment.Exit(2); break; }
}
