namespace Samples.BrowserHost;
public static class Program
{
    public static void Main(string[] args)
    {
        string result=Verification.Run();
        if(args.Length!=1)throw new ArgumentException("Pass a new result JSON path.");
        if(File.Exists(args[0]))throw new IOException("Output exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);File.WriteAllText(args[0],result);
        Console.WriteLine("Browser Game Host portable verification passed: "+args[0]);
    }
}
