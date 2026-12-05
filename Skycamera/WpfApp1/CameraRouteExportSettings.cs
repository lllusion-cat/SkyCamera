using System.IO;
using System.Text.Json;

namespace WpfApp1;

internal sealed class CameraRouteExportSettings(string file=null)
{
    private readonly string _file=file??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyCamera","route-export.json");
    internal string DirectoryPath { get; private set; }="";
    internal string Error { get; private set; }="";
    internal void Load()
    {
        try{
            if(!File.Exists(_file)){DirectoryPath="";Error="";return;}
            string path=JsonSerializer.Deserialize<string>(File.ReadAllText(_file))??"";
            if(path.Length>0&&!Path.IsPathFullyQualified(path))throw new InvalidDataException("导出目录必须是完整路径。");
            DirectoryPath=path;Error="";
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){DirectoryPath="";Error=ex.Message;}
    }
    internal void Save(string path)
    {
        path=(path??"").Trim();
        if(path.Length>0){
            if(!Path.IsPathFullyQualified(path))throw new InvalidDataException("请输入完整的导出文件夹路径。");
            path=Path.GetFullPath(path);if(File.Exists(path))throw new InvalidDataException("该路径是文件，请选择文件夹。");
            Directory.CreateDirectory(path);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
        string temp=_file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(path));File.Move(temp,_file,true);DirectoryPath=path;Error="";}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
