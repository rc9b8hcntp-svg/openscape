using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OpenScape;

// A page file is plain data. Links are limited to http and https. An app shortcut can only name a
// local .exe or .lnk, without arguments, and OpenScape asks before it opens it for the first time.
internal sealed class PageBlock
{
    public string Type {get;set;}="text";
    public string Text {get;set;}="";
    public string Url {get;set;}="";
    public string Date {get;set;}="";
    public string Data {get;set;}="";
    public string Path {get;set;}="";
    public List<string> Items {get;set;}=new();
    // Position and width on the page canvas. Null in pages made before the visual editor.
    public double? X {get;set;}
    public double? Y {get;set;}
    public double? Width {get;set;}
    // Zoom of the zone: its width and height grow together. Null means 1.
    public double? Scale {get;set;}
}

internal sealed class CustomPage
{
    public string Format {get;set;}="openscape-page";
    public int Version {get;set;}=2;
    public string Id {get;set;}=Guid.NewGuid().ToString("N");
    public string Title {get;set;}="My page";
    public List<PageBlock> Blocks {get;set;}=new();
    // The small view shown when the pointer hovers the island. Empty: the page is not in hover.
    public List<PageBlock> HoverBlocks {get;set;}=new();

    internal const string Extension=".openscape-page";
    internal const string FileFilter="OpenScape page (*.openscape-page)|*.openscape-page";
    internal const int MaxTitle=40,MaxBlocks=40,MaxText=4000,MaxItems=30,MaxImageBytes=2*1024*1024,MaxFileBytes=8*1024*1024;
    internal const double CanvasWidth=360,MinBlockWidth=60,MaxY=4000,MinScale=0.4,MaxScale=4,HoverCanvasHeight=124;
    internal static readonly string[] Types={"heading","text","link","app","checklist","image","clock","date","greeting","countdown","battery","cpu","memory","separator"};
    private static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true,WriteIndented=true};

    internal static bool IsWebLink(string? value)
        =>Uri.TryCreate(value,UriKind.Absolute,out var uri) && (uri.Scheme==Uri.UriSchemeHttp || uri.Scheme==Uri.UriSchemeHttps) && uri.Host.Length>0;
    // Local drive paths only: a network path could run a remote program.
    internal static bool IsAppPath(string? value)
    {
        if(value==null || value.Length<8 || value.Length>260)return false;
        if(!char.IsAsciiLetter(value[0]) || value[1]!=':' || value[2]!='\\' || value.IndexOf(':',2)>=0)return false;
        if(value.Any(c=>char.IsControl(c) || "\"<>|?*/".Contains(c)))return false;
        return value.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || value.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool TryDate(string? value,out DateTime date)
        =>DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date);

    internal static CustomPage Parse(string json)
    {
        CustomPage? page;
        try{page=JsonSerializer.Deserialize<CustomPage>(json,Json);}
        catch(JsonException){throw new InvalidDataException("This file is not a valid OpenScape page.");}
        if(page==null || page.Format!="openscape-page")throw new InvalidDataException("This file is not an OpenScape page.");
        if(page.Version is <1 or >2)throw new InvalidDataException("This page was made with a newer version of OpenScape.");
        page.Version=2;page.Normalize();return page;
    }
    internal string Serialize(){Normalize();return JsonSerializer.Serialize(this,Json);}
    internal void Normalize()
    {
        static string Limit(string? value,int max){value??="";return value.Length<=max?value:value[..max];}
        // The identifier becomes a file name, so anything other than a plain GUID is replaced.
        Id=Guid.TryParseExact(Id,"N",out var id)?id.ToString("N"):Guid.NewGuid().ToString("N");
        Title=Limit(Title,MaxTitle).Trim();if(Title.Length==0)Title="My page";
        static List<PageBlock> Known(List<PageBlock>? blocks)=>(blocks??new()).Where(b=>b!=null && Types.Contains(b.Type)).Take(MaxBlocks).ToList();
        Blocks=Known(Blocks);HoverBlocks=Known(HoverBlocks);
        foreach(var block in Blocks.Concat(HoverBlocks))
        {
            block.Text=Limit(block.Text,MaxText);
            block.Url=IsWebLink(block.Url) && block.Url.Length<=2048?block.Url:"";
            if(block.Type=="app")block.Url="";
            block.Path=block.Type=="app" && IsAppPath(block.Path)?block.Path:"";
            static double? Clamp(double? value,double min,double max)=>value is {} v && double.IsFinite(v)?Math.Clamp(v,min,max):null;
            block.Width=Clamp(block.Width,MinBlockWidth,CanvasWidth);
            block.X=Clamp(block.X,0,CanvasWidth-(block.Width??MinBlockWidth));
            block.Y=Clamp(block.Y,0,MaxY);
            block.Scale=Clamp(block.Scale,MinScale,MaxScale);
            block.Date=TryDate(block.Date,out _)?block.Date:"";
            block.Items=(block.Items??new()).Where(i=>!string.IsNullOrWhiteSpace(i)).Take(MaxItems).Select(i=>Limit(i.Trim(),200)).ToList();
            block.Data??="";
            if(block.Type!="image" || block.Data.Length>MaxImageBytes/3*4+4)block.Data="";
            else if(block.Data.Length>0 && !Convert.TryFromBase64String(block.Data,new byte[block.Data.Length],out _))block.Data="";
        }
    }
    internal static CustomPage Read(string path)
    {
        if(new FileInfo(path).Length>MaxFileBytes)throw new InvalidDataException("This page file is too large (8 MB maximum).");
        return Parse(File.ReadAllText(path));
    }
}

// Imported pages live in the OpenScape data folder, one file each.
internal sealed class CustomPageLibrary
{
    private readonly string folder;
    private readonly Action<Exception> log;
    private List<CustomPage>? pages;
    private HashSet<string>? ticked;
    internal const int MaxPages=20;
    internal event Action? Changed;
    internal CustomPageLibrary(string dataDirectory,Action<Exception> log){folder=Path.Combine(dataDirectory,"pages");this.log=log;}
    private string FileFor(string id)=>Path.Combine(folder,id+CustomPage.Extension);
    private string StateFile=>Path.Combine(folder,"checklists.json");

    internal IReadOnlyList<CustomPage> All
    {
        get
        {
            if(pages!=null)return pages;
            pages=new();
            if(!Directory.Exists(folder))return pages;
            foreach(string file in Directory.GetFiles(folder,"*"+CustomPage.Extension).OrderBy(File.GetCreationTimeUtc))
            {
                if(pages.Count>=MaxPages)break;
                try{var page=CustomPage.Read(file);if(pages.All(p=>p.Id!=page.Id))pages.Add(page);}
                catch(Exception ex){log(ex);}
            }
            return pages;
        }
    }
    internal CustomPage? Find(string id)=>All.FirstOrDefault(p=>p.Id==id);
    // Importing a newer copy of a page replaces the previous one.
    internal CustomPage Import(string path)
    {
        var page=CustomPage.Read(path);
        if(Find(page.Id)==null && All.Count>=MaxPages)throw new InvalidOperationException($"You can import up to {MaxPages} pages.");
        Directory.CreateDirectory(folder);
        File.WriteAllText(FileFor(page.Id)+".tmp",page.Serialize());File.Move(FileFor(page.Id)+".tmp",FileFor(page.Id),true);
        pages=null;Changed?.Invoke();return page;
    }
    internal void Remove(string id)
    {
        if(Find(id)==null)return;
        File.Delete(FileFor(id));pages=null;
        Ticked.RemoveWhere(key=>key.StartsWith(id+"|",StringComparison.Ordinal));SaveTicked();
        Changed?.Invoke();
    }
    private HashSet<string> Ticked
    {
        get
        {
            if(ticked!=null)return ticked;
            try{ticked=File.Exists(StateFile)?JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(StateFile)):null;}
            catch(Exception ex){log(ex);}
            return ticked??=new();
        }
    }
    internal bool IsTicked(string page,string item)=>Ticked.Contains(page+"|"+item);
    internal void SetTicked(string page,string item,bool value)
    {
        if(value)Ticked.Add(page+"|"+item);else Ticked.Remove(page+"|"+item);
        SaveTicked();
    }
    private void SaveTicked()
    {
        try{Directory.CreateDirectory(folder);File.WriteAllText(StateFile,JsonSerializer.Serialize(Ticked));}
        catch(Exception ex){log(ex);}
    }
}
