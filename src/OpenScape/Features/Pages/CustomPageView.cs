using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenScape;

// Draws a page both in the island and in the Page Creator preview. It does not depend on App,
// because the Page Creator runs without the island services.
internal static class CustomPageView
{
    internal static FrameworkElement Build(CustomPage page,Func<string,bool> isTicked,Action<string,bool> tick,Action<string> openLink,Action<string> openApp)
    {
        var panel=new StackPanel{Margin=new(3,0,3,0)};
        var title=UI.Text(page.Title,19);title.FontWeight=FontWeights.SemiBold;title.Margin=new(0,0,0,10);panel.Children.Add(title);
        // Pages without positions keep the original stacked layout.
        bool free=page.Blocks.Count>0 && page.Blocks.All(b=>b.X!=null && b.Y!=null);
        var canvas=new PageCanvas{Width=CustomPage.CanvasWidth};
        for(int index=0;index<page.Blocks.Count;index++)
        {
            var block=page.Blocks[index];
            if(Element(block,index,isTicked,tick,openLink,openApp) is not {} view)continue;
            if(free){Place(view,block);Zoom(view,block);canvas.Children.Add(view);}
            else{view.Margin=new(0,0,0,10);panel.Children.Add(view);}
        }
        if(free)panel.Children.Add(new Viewbox{Child=canvas,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left});
        return panel;
    }
    // The hover view has a fixed height and no title; taller content is shrunk to fit.
    internal static FrameworkElement BuildHover(CustomPage page,Func<string,bool> isTicked,Action<string,bool> tick,Action<string> openLink,Action<string> openApp)
    {
        var canvas=new PageCanvas{Width=CustomPage.CanvasWidth,MinHeight=CustomPage.HoverCanvasHeight};
        for(int index=0;index<page.HoverBlocks.Count;index++)
        {
            var block=page.HoverBlocks[index];
            // Offset indexes keep hover checklists apart from the ones of the opened page.
            if(Element(block,CustomPage.MaxBlocks+index,isTicked,tick,openLink,openApp) is not {} view)continue;
            Place(view,block);Zoom(view,block);canvas.Children.Add(view);
        }
        return new Border{Child=new Viewbox{Child=canvas,StretchDirection=StretchDirection.DownOnly,VerticalAlignment=VerticalAlignment.Top}};
    }
    internal static void Place(FrameworkElement view,PageBlock block)
    {
        view.Width=block.Width??CustomPage.CanvasWidth;
        Canvas.SetLeft(view,block.X??0);Canvas.SetTop(view,block.Y??0);
    }
    // The content is laid out at its unzoomed width, then scaled, so it keeps its proportions.
    internal static void Zoom(FrameworkElement view,PageBlock block)
    {
        double scale=block.Scale??1;
        view.Width=(block.Width??CustomPage.CanvasWidth)/scale;
        view.LayoutTransform=new ScaleTransform(scale,scale);
    }
    internal static FrameworkElement? Element(PageBlock block,int index,Func<string,bool> isTicked,Action<string,bool> tick,Action<string> openLink,Action<string> openApp)
    {
        switch(block.Type)
        {
            case "heading":var heading=UI.Text(block.Text,15);heading.FontWeight=FontWeights.SemiBold;return heading;
            case "text":return UI.Text(block.Text,12);
            case "link":
                if(!CustomPage.IsWebLink(block.Url))return null;
                string url=block.Url;var button=UI.Button(block.Text.Length>0?block.Text:url,()=>openLink(url));button.ToolTip=url;button.HorizontalAlignment=HorizontalAlignment.Left;return button;
            case "app":
                if(!CustomPage.IsAppPath(block.Path))return null;
                string path=block.Path,name=block.Text.Length>0?block.Text:System.IO.Path.GetFileNameWithoutExtension(path);
                var shortcut=UI.Button(name,()=>openApp(path));
                var face=new StackPanel();
                if(AppIcon(path) is {} icon)face.Children.Add(new Image{Source=icon,Width=32,Height=32,Margin=new(0,0,0,4)});
                var label=UI.Text(name,11);label.TextAlignment=TextAlignment.Center;face.Children.Add(label);
                shortcut.Content=face;shortcut.Height=double.NaN;shortcut.Padding=new(6);shortcut.ToolTip=path;UI.Named(shortcut,name);return shortcut;
            case "checklist":
                var list=new StackPanel();
                for(int i=0;i<block.Items.Count;i++)
                {
                    string item=block.Items[i],key=index+":"+item;
                    var check=new CheckBox{Content=item,IsChecked=isTicked(key),Margin=new(0,0,0,6)};
                    check.Click+=(_,_)=>tick(key,check.IsChecked==true);list.Children.Add(check);
                }
                return list;
            case "image":
                return Picture(block.Data) is {} source?new Image{Source=source,MaxHeight=180,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left}:null;
            case "clock":return Dynamic(30,()=>DateTime.Now.ToString("HH:mm"));
            case "date":return Dynamic(14,()=>DateTime.Now.ToString("D"));
            case "greeting":
                return Dynamic(17,()=>
                {
                    int hour=DateTime.Now.Hour;
                    string hello=hour<5?"Good night":hour<12?"Good morning":hour<18?"Good afternoon":"Good evening";
                    return block.Text.Length>0?hello+", "+block.Text:hello;
                });
            case "countdown":
                if(!CustomPage.TryDate(block.Date,out var target))return null;
                return Dynamic(15,()=>
                {
                    int left=(target-DateTime.Today).Days;
                    string when=left>1?left+" days left":left==1?"Tomorrow":left==0?"Today":-left+(left==-1?" day ago":" days ago");
                    return block.Text.Length>0?block.Text+" · "+when:when;
                });
            case "battery":return Dynamic(14,PageReadings.Battery);
            case "cpu":var cpu=new PageReadings.Cpu();return Dynamic(14,cpu.Read);
            case "memory":return Dynamic(14,PageReadings.Memory);
            case "separator":return new Border{Height=1,Background=UI.Brush("#35FFFFFF")};
            default:return null;
        }
    }
    private static TextBlock Dynamic(double size,Func<string> value)
    {
        var text=UI.Text("",size);Live(text,()=>text.Text=value());return text;
    }
    // Icons are read on this computer only, never carried in the page file.
    private static ImageSource? AppIcon(string path)
    {
        try
        {
            if(!CustomPage.IsAppPath(path) || new DriveInfo(path[..3]).DriveType==DriveType.Network || !File.Exists(path))return null;
            using var icon=System.Drawing.Icon.ExtractAssociatedIcon(path);
            if(icon==null)return null;
            var image=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();return image;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException){return null;}
    }
    internal static void OpenApp(string path)
    {
        if(!CustomPage.IsAppPath(path) || new DriveInfo(path[..3]).DriveType==DriveType.Network || !File.Exists(path))
            throw new FileNotFoundException("This app is not on this computer.");
        Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=System.IO.Path.GetDirectoryName(path)!});
    }
    // The timer only runs while the element is on screen.
    private static void Live(FrameworkElement owner,Action refresh)
    {
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};timer.Tick+=(_,_)=>refresh();refresh();
        owner.IsVisibleChanged+=(_,_)=>{if(owner.IsVisible){refresh();timer.Start();}else timer.Stop();};
        owner.Unloaded+=(_,_)=>timer.Stop();
    }
    internal static BitmapImage? Picture(string data)
    {
        if(data.Length==0)return null;
        try
        {
            using var stream=new MemoryStream(Convert.FromBase64String(data));
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=800;image.StreamSource=stream;image.EndInit();image.Freeze();return image;
        }
        catch(Exception ex) when(ex is FormatException or NotSupportedException or IOException or ArgumentException or System.Runtime.InteropServices.COMException){return null;}
    }
    internal static void OpenWebLink(string url)
    {
        if(CustomPage.IsWebLink(url))Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }
}
