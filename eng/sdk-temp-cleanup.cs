using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
public class SdkTempCleanupResult {
 public string Root,Status="Kept",Reason;
 public long Files,DeletedFiles,FreedBytes;
 public int[] Holders=new int[0];
}
public static class SdkTempCleanup {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFileW(string p,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info i);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h,int kind,out Standard i,uint size);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetFileInformationByHandle(SafeFileHandle h,int kind,ref Basic i,uint size);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetFileInformationByHandle(SafeFileHandle h,int kind,ref int flag,uint size);
 [StructLayout(LayoutKind.Sequential)] struct Info { public uint Attributes;public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;public uint Volume,High,Low,Links,IndexHigh,IndexLow; }
 [StructLayout(LayoutKind.Sequential)] struct Standard { public long Allocated,Length;public uint Links;public byte DeletePending,Directory; }
 [StructLayout(LayoutKind.Sequential)] struct Basic { public long Created,Accessed,Written,Changed;public uint Attributes; }
 [StructLayout(LayoutKind.Sequential)] struct Unique { public uint Pid;public System.Runtime.InteropServices.ComTypes.FILETIME Start; }
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct ProcessInfo {public Unique Process;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string App;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Service;public int Type;public uint Status,Session;[MarshalAs(UnmanagedType.Bool)]public bool Restartable;}
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)] static extern int RmStartSession(out uint session,int flags,System.Text.StringBuilder key);
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)] static extern int RmRegisterResources(uint session,uint count,string[] files,uint apps,IntPtr processes,uint services,IntPtr names);
 [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint session,out uint needed,ref uint count,[In,Out]ProcessInfo[] list,out uint reason);
 [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);
 static void Guard(string root,string temp) {
  root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);temp=Path.GetFullPath(temp).TrimEnd(Path.DirectorySeparatorChar);
  if(!string.Equals(Path.GetDirectoryName(root),temp,StringComparison.OrdinalIgnoreCase)||!Regex.IsMatch(Path.GetFileName(root),@"^(lg[0-9a-z]|ws7|wh7|lh7)-[a-f0-9]{8}$"))throw new IOException("SDK_TEMP_SCOPE");
  for(var d=new DirectoryInfo(root);d!=null;d=d.Parent)if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("SDK_TEMP_REPARSE: "+d.FullName);
 }
 public static void Validate(string root,string temp) { Guard(root,temp); }
 public static int WriteProbe(string path) {using(var h=CreateFileW(@"\\?\"+path,0x10182,0,IntPtr.Zero,3,0x200000,IntPtr.Zero))return h.IsInvalid?Marshal.GetLastWin32Error():0;}
 public static int[] Holders(string[] files) {
  if(files.Length==0)return new int[0];uint session;int error=RmStartSession(out session,0,new System.Text.StringBuilder(33));if(error!=0)throw new IOException("RM_START_"+error);
  try {
   // Register in bounded batches, then query once. No shutdown/restart API is used.
   for(int offset=0;offset<files.Length;offset+=1000){int n=Math.Min(1000,files.Length-offset);var batch=new string[n];Array.Copy(files,offset,batch,0,n);error=RmRegisterResources(session,(uint)n,batch,0,IntPtr.Zero,0,IntPtr.Zero);if(error!=0)throw new IOException("RM_REGISTER_"+error);}
   uint needed,count=0,reason;error=RmGetList(session,out needed,ref count,null,out reason);
   if(error==0)return new int[0];if(error!=234)throw new IOException("RM_LIST_"+error);
   var list=new ProcessInfo[needed];count=needed;error=RmGetList(session,out needed,ref count,list,out reason);if(error!=0)throw new IOException("RM_LIST_"+error);
   var ids=new List<int>();for(int i=0;i<count;i++)ids.Add((int)list[i].Process.Pid);return ids.ToArray();
  }finally{RmEndSession(session);}
 }
 public static SdkTempCleanupResult Delete(string root,string temp,int minimumIdleMinutes) {
  var result=new SdkTempCleanupResult{Root=root};var handles=new List<SafeFileHandle>();var infos=new List<Info>();var standard=new List<Standard>();var files=new List<string>();var dirs=new List<string>();
  try {
   Guard(root,temp);if(!Directory.Exists(root)){result.Status="Absent";return result;}
   var pending=new Stack<string>();pending.Push(root);DateTime cutoff=DateTime.UtcNow.AddMinutes(-minimumIdleMinutes);
   while(pending.Count>0){var d=new DirectoryInfo(pending.Pop());if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("SDK_TEMP_REPARSE");dirs.Add(d.FullName);
    foreach(var f in d.EnumerateFileSystemInfos()){
     if((f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("SDK_TEMP_REPARSE");
     if((f.Attributes&FileAttributes.Directory)!=0)pending.Push(f.FullName);else{if(minimumIdleMinutes>0&&f.LastWriteTimeUtc>cutoff)throw new IOException("SDK_TEMP_RECENT");files.Add(f.FullName);}
    }
   }
   result.Files=files.Count;
   // Write access rejects mapped executable images before anything is deleted.
   // Read-only images cannot use that probe, so ask Restart Manager just for those.
   var readOnlyImages=new List<string>();foreach(var path in files)if((File.GetAttributes(path)&FileAttributes.ReadOnly)!=0&&Regex.IsMatch(Path.GetExtension(path),@"^\.(exe|dll|pyd|node)$",RegexOptions.IgnoreCase))readOnlyImages.Add(path);
   result.Holders=Holders(readOnlyImages.ToArray());if(result.Holders.Length>0){result.Reason="SDK_TEMP_IN_USE";return result;}
   // Acquire every file first, so ordinary busy-file failures leave the entire tree intact.
   foreach(var path in files){uint access=(File.GetAttributes(path)&FileAttributes.ReadOnly)!=0?0x10180u:0x10182u;var h=CreateFileW(@"\\?\"+path,access,0,IntPtr.Zero,3,0x200000,IntPtr.Zero);if(h.IsInvalid){int error=Marshal.GetLastWin32Error();h.Dispose();throw new System.ComponentModel.Win32Exception(error);}handles.Add(h);Info i;Standard s;if(!GetFileInformationByHandle(h,out i)||!GetFileInformationByHandleEx(h,1,out s,(uint)Marshal.SizeOf<Standard>()))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());if((i.Attributes&0x400)!=0)throw new IOException("SDK_TEMP_REPARSE");if(i.Links>1&&(i.Attributes&1)!=0)throw new IOException("SDK_TEMP_READONLY_SHARED");infos.Add(i);standard.Add(s);}
   for(int n=0;n<handles.Count;n++){var i=infos[n];uint writable=i.Attributes&~1u;if(writable==0)writable=0x80;var b=new Basic{Attributes=writable};bool changed=false;
    if((i.Attributes&1)!=0){if(!SetFileInformationByHandle(handles[n],0,ref b,(uint)Marshal.SizeOf<Basic>()))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());changed=true;}
    int delete=1;if(!SetFileInformationByHandle(handles[n],4,ref delete,4)){int error=Marshal.GetLastWin32Error();if(changed){b.Attributes=i.Attributes;SetFileInformationByHandle(handles[n],0,ref b,(uint)Marshal.SizeOf<Basic>());}throw new System.ComponentModel.Win32Exception(error);}
    result.DeletedFiles++;if(i.Links==1)result.FreedBytes+=standard[n].Allocated;
   }
   result.Status="Deleted";
  }catch(Exception e){result.Status=result.DeletedFiles==0?"Kept":"Partial";result.Reason=e.Message;}
  finally{foreach(var h in handles)h.Dispose();}
  if(result.Status=="Deleted"){dirs.Sort((a,b)=>b.Length.CompareTo(a.Length));foreach(var d in dirs){try{Directory.Delete(d,false);}catch(Exception e){result.Status="Partial";result.Reason=e.Message;}}}
  return result;
 }
}
