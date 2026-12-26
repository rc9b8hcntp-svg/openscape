using System;
using System.IO;

namespace OpenScape;

internal static class CustomPageTests
{
    internal static void Run(Action<string,bool> test)
    {
        var page=new CustomPage{Title="Home"};
        page.Blocks.Add(new(){Type="link",Text="Docs",Url="https://example.com"});
        page.Blocks.Add(new(){Type="checklist",Items=new(){"One","Two"}});
        var copy=CustomPage.Parse(page.Serialize());
        test("Custom page round trip",copy.Id==page.Id && copy.Title=="Home" && copy.Blocks.Count==2 && copy.Blocks[1].Items.Count==2);
        var unsafePage=CustomPage.Parse("{\"format\":\"openscape-page\",\"id\":\"..\\\\..\\\\x\",\"blocks\":[{\"type\":\"link\",\"url\":\"file:///C:/Windows/System32/cmd.exe\"},{\"type\":\"program\"}]}");
        test("Custom page rejects programs and unsafe ids",unsafePage.Blocks.Count==1 && unsafePage.Blocks[0].Url.Length==0 && Guid.TryParseExact(unsafePage.Id,"N",out _));
        var apps=CustomPage.Parse("{\"format\":\"openscape-page\",\"version\":2,\"blocks\":[{\"type\":\"app\",\"path\":\"C:\\\\Tools\\\\a.exe\",\"x\":900,\"y\":-5,\"width\":90},{\"type\":\"app\",\"path\":\"\\\\\\\\server\\\\a.exe\"},{\"type\":\"app\",\"path\":\"C:\\\\x.bat\"}]}");
        test("Custom page keeps local apps only",apps.Blocks[0].Path=="C:\\Tools\\a.exe" && apps.Blocks[1].Path.Length==0 && apps.Blocks[2].Path.Length==0);
        test("Custom page positions stay on the canvas",apps.Blocks[0].X==CustomPage.CanvasWidth-90 && apps.Blocks[0].Y==0);
        var zoomed=CustomPage.Parse("{\"format\":\"openscape-page\",\"version\":2,\"blocks\":[{\"type\":\"clock\",\"x\":20,\"y\":30,\"width\":180,\"scale\":1.5},{\"type\":\"date\",\"scale\":99}]}");
        test("Custom page keeps zone proportions",CustomPage.Parse(zoomed.Serialize()).Blocks[0].Scale==1.5 && zoomed.Blocks[1].Scale==CustomPage.MaxScale);
        var both=new CustomPage();both.HoverBlocks.Add(new(){Type="clock",X=900});
        var reread=CustomPage.Parse(both.Serialize());
        test("Custom page keeps its hover view",reread.Blocks.Count==0 && reread.HoverBlocks.Count==1 && reread.HoverBlocks[0].X==CustomPage.CanvasWidth-CustomPage.MinBlockWidth);
        bool refused=false;try{CustomPage.Parse("{\"format\":\"other\"}");}catch(InvalidDataException){refused=true;}
        test("Custom page refuses foreign files",refused);
        string root=Path.Combine(Path.GetTempPath(),"openscape-pages-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);string file=Path.Combine(root,"home"+CustomPage.Extension);File.WriteAllText(file,page.Serialize());
            var library=new CustomPageLibrary(root,_=>{});library.Import(file);library.Import(file);
            test("Importing the same page replaces it",library.All.Count==1);
            library.SetTicked(page.Id,"1:One",true);
            test("Custom checklist state persists",new CustomPageLibrary(root,_=>{}).IsTicked(page.Id,"1:One"));
            library.Remove(page.Id);test("Custom page removal",new CustomPageLibrary(root,_=>{}).All.Count==0);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
