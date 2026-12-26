using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace OpenScape;

public sealed partial class OverlayWindow
{
    private const string CustomPagePrefix="custom:";
    private static bool IsCustomPage(string page)=>page.StartsWith(CustomPagePrefix,StringComparison.Ordinal);
    private string[] CustomPageIds()=>app.Pages.All.Select(p=>CustomPagePrefix+p.Id).ToArray();
    private FrameworkElement BuildCustomPage(CustomPage page)
        =>CustomPageView.Build(page,item=>app.Pages.IsTicked(page.Id,item),(item,value)=>app.Pages.SetTicked(page.Id,item,value),url=>
        {
            try{CustomPageView.OpenWebLink(url);Collapse();}
            catch(Exception ex){app.Store.Log(ex);app.Notify("Could not open link",ex.Message);}
        },path=>OpenPageApp(page.Id,path));
    private string[] HoverCustomPageIds()=>app.Pages.All.Where(p=>p.HoverBlocks.Count>0).Select(p=>CustomPagePrefix+p.Id).ToArray();
    private FrameworkElement BuildCustomHover(string id)
        =>app.Pages.Find(id[CustomPagePrefix.Length..]) is {} page?CustomPageView.BuildHover(page,item=>app.Pages.IsTicked(page.Id,item),(item,value)=>app.Pages.SetTicked(page.Id,item,value),url=>
        {
            try{CustomPageView.OpenWebLink(url);Collapse();}
            catch(Exception ex){app.Store.Log(ex);app.Notify("Could not open link",ex.Message);}
        },path=>OpenPageApp(page.Id,path)):new Border();
    // A page may come from someone else: the first start of each app is confirmed here.
    private void OpenPageApp(string pageId,string path)
    {
        try
        {
            string key="app:"+path;
            if(!app.Pages.IsTicked(pageId,key))
            {
                var answer=MessageBox.Show("Open this app from your custom page?\n\n"+path+"\n\nOnly continue if you trust the page.","OpenScape",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No);
                if(answer!=MessageBoxResult.Yes)return;
                app.Pages.SetTicked(pageId,key,true);
            }
            CustomPageView.OpenApp(path);Collapse();
        }
        catch(Exception ex){app.Store.Log(ex);app.Notify("Could not open app",ex.Message);}
    }
    private void CustomPagesChanged()
    {
        bodyDirty=true;
        RefreshCustomPeeks();
        if(expanded){EnsureBody();ResizeToolPanel();}
    }
}
