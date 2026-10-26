using SdkExamples;
int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
var original=new StateCheckpoint();
original.Step(true,false);original.Step(true,false);
Check(original.State.Activations==1,"held action creates one activation");
byte[] held=original.Save();
var restored=new StateCheckpoint();Check(restored.TryLoad(held),"restore held input");
restored.Step(true,false);original.Step(true,false);
Check(restored.State.Activations==1&&restored.Save().AsSpan().SequenceEqual(original.Save()),"held input continuation bytes");
original.Step(false,true);byte[] paused=original.Save();
Check(original.State.Phase=="paused","phase checkpoint");
Check(restored.TryLoad(paused),"restore pause");
long motion=restored.State.MotionTicks;
restored.Step(true,true);original.Step(true,true);
Check(restored.State.MotionTicks==motion&&restored.State.Phase=="paused","held pause creates no second toggle");
Check(restored.Save().AsSpan().SequenceEqual(original.Save()),"paused continuation bytes");
for(int i=0;i<12;i++){bool action=i%3==0,pause=i==3;original.Step(action,pause);restored.Step(action,pause);}
Check(restored.Save().AsSpan().SequenceEqual(original.Save()),"resumed deterministic continuation");
Check(restored.Inspect()==System.Text.Encoding.UTF8.GetString(restored.Save()),"inspect equals save projection");
var display=restored.BuildFrame();
Check(display.Scene.Instances[0].World==restored.DisplayTransform&&display.Binding.Tick==restored.State.Steps,"display uses authoritative state");
byte[] before=restored.Save();
Check(!restored.TryLoad("{}"u8)&&!restored.TryLoad("{bad"u8),"missing or malformed checkpoint rejected");
string damaged=restored.Inspect().Replace("\"Phase\": \"running\"","\"Phase\": \"unknown\"").Replace("\"Phase\": \"paused\"","\"Phase\": \"unknown\"");
Check(!restored.TryLoad(System.Text.Encoding.UTF8.GetBytes(damaged)),"unknown phase rejected");
Check(before.AsSpan().SequenceEqual(restored.Save()),"failed loads retain accepted bytes");
Check(!restored.TryLoad(new byte[4097]),"example checkpoint bound");
Console.WriteLine($"State checkpoint: {checks} checks passed.");
