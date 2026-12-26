using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace OpenScape;

// The optional second app chosen during setup: it writes page files that Settings can import.
internal static class PageCreator
{
    internal static void Run()
    {
        var application=new Application();application.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/OpenScape;component/Theme.xaml",UriKind.Relative)});
        application.DispatcherUnhandledException+=(_,e)=>{e.Handled=true;MessageBox.Show(e.Exception.Message,"OpenScape Page Creator",MessageBoxButton.OK,MessageBoxImage.Warning);};
        application.Run(CreateWindow());
    }
    internal static Window CreateWindow()
    {
        var page=new CustomPage();bool dirty=false,loading=false,hover=false;
        // The view being edited: the opened page or the hover one.
        List<PageBlock> Current()=>hover?page.HoverBlocks:page.Blocks;
        var window=new Window{Title="OpenScape Page Creator",Width=1000,Height=680,MinWidth=820,MinHeight=480,WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=UI.Brush("#101114")};
        window.Icon=System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/island.ico"));window.SourceInitialized+=(_,_)=>Native.DarkTitleBar(window);
        var title=UI.Input("Page title",page.Title);title.MaxLength=CustomPage.MaxTitle;
        var editors=new StackPanel();var preview=new StackPanel();
        var canvas=new PageCanvas{Width=CustomPage.CanvasWidth,MinHeight=300,Background=Brushes.Transparent};
        PageBlock? selected=null;
        var status=UI.Text("Drag a zone to move it, drag its corner to resize it in proportion, then save and import the page in OpenScape Settings.",11,UI.Muted);
        FrameworkElement View(PageBlock block,int index)
            =>CustomPageView.Element(block,index,_=>false,(_,_)=>{},_=>{},_=>{})
              ??new Border{Padding=new(8),BorderThickness=new(1),BorderBrush=UI.Brush("#35FFFFFF"),Child=UI.Text("Set up this "+block.Type,11,UI.Muted)};
        // New elements, and pages made before the visual editor, are stacked under the others.
        void Arrange()
        {
            double Height(PageBlock block)
            {
                var view=View(block,0);CustomPageView.Zoom(view,block);view.Measure(new Size(block.Width??CustomPage.CanvasWidth,double.PositiveInfinity));return Math.Max(view.DesiredSize.Height,24);
            }
            double bottom=Current().Where(b=>b.Y!=null).Select(b=>b.Y!.Value+Height(b)+10).DefaultIfEmpty(0).Max();
            foreach(var block in Current())
            {
                // New zones leave room to be moved sideways.
                block.Width??=block.Type=="app"?90:block.Type=="separator"?CustomPage.CanvasWidth:CustomPage.CanvasWidth/2;block.X??=0;
                if(block.Y!=null)continue;
                block.Y=Math.Min(bottom,CustomPage.MaxY);bottom+=Height(block)+10;
            }
        }
        // Each element is covered by a drag surface, with a handle on the right edge for its width
        // and one in the corner to resize the whole zone in proportion.
        void Preview()
        {
            Arrange();canvas.Children.Clear();preview.Children.Clear();
            // The canvas may still be inside the frame of the previous hover preview.
            if(canvas.Parent is Panel owner)owner.Children.Remove(canvas);
            canvas.MinHeight=hover?CustomPage.HoverCanvasHeight:300;
            if(hover)
            {
                // The frame shows the room available in hover.
                var area=new Grid();area.Children.Add(canvas);
                area.Children.Add(new Border{Height=CustomPage.HoverCanvasHeight,VerticalAlignment=VerticalAlignment.Top,BorderThickness=new(1),BorderBrush=UI.Brush("#5B9DFF"),IsHitTestVisible=false});
                preview.Children.Add(area);
                preview.Children.Add(UI.Text("Hover view: keep zones inside the frame, or they are shrunk to fit.",11,UI.Muted));
            }
            else
            {
                var heading=UI.Text(page.Title,19);heading.FontWeight=FontWeights.SemiBold;heading.Margin=new(0,0,0,10);preview.Children.Add(heading);preview.Children.Add(canvas);
            }
            for(int i=0;i<Current().Count;i++)
            {
                var block=Current()[i];int index=i;
                var holder=new Grid{MinHeight=28};CustomPageView.Place(holder,block);
                var view=View(block,index);view.IsHitTestVisible=false;view.VerticalAlignment=VerticalAlignment.Top;view.HorizontalAlignment=HorizontalAlignment.Left;CustomPageView.Zoom(view,block);holder.Children.Add(view);
                var drag=Handle(Cursors.SizeAll,block==selected?"#5B9DFF":"#25FFFFFF","#00000000");UI.Named(drag,"Move "+block.Type);
                var size=Handle(Cursors.SizeWE,"#00000000","#5B9DFF");size.Width=8;size.Height=12;size.HorizontalAlignment=HorizontalAlignment.Right;size.VerticalAlignment=VerticalAlignment.Center;UI.Named(size,"Resize "+block.Type);
                var corner=Handle(Cursors.SizeNWSE,"#FFFFFFFF","#5B9DFF");corner.Width=9;corner.Height=9;corner.HorizontalAlignment=HorizontalAlignment.Right;corner.VerticalAlignment=VerticalAlignment.Bottom;UI.Named(corner,"Scale "+block.Type);
                void Update(){CustomPageView.Place(holder,block);CustomPageView.Zoom(view,block);canvas.InvalidateMeasure();dirty=true;}
                drag.DragStarted+=(_,_)=>
                {
                    selected=block;
                    foreach(Grid other in canvas.Children)((Thumb)other.Children[1]).BorderBrush=UI.Brush(other==holder?"#5B9DFF":"#25FFFFFF");
                    if(index<editors.Children.Count)((FrameworkElement)editors.Children[index]).BringIntoView();
                };
                drag.DragDelta+=(_,e)=>
                {
                    block.X=Math.Clamp(block.X!.Value+e.HorizontalChange,0,CustomPage.CanvasWidth-block.Width!.Value);
                    block.Y=Math.Clamp(block.Y!.Value+e.VerticalChange,0,CustomPage.MaxY);Update();
                };
                size.DragDelta+=(_,e)=>{block.Width=Math.Clamp(block.Width!.Value+e.HorizontalChange,CustomPage.MinBlockWidth,CustomPage.CanvasWidth-block.X!.Value);Update();};
                corner.DragDelta+=(_,e)=>
                {
                    double width=block.Width!.Value,height=Math.Max(holder.ActualHeight,1),scale=block.Scale??1;
                    double factor=1+(e.HorizontalChange*width+e.VerticalChange*height)/(width*width+height*height);
                    factor=Math.Clamp(factor,Math.Max(CustomPage.MinBlockWidth/width,CustomPage.MinScale/scale),Math.Min(CustomPage.CanvasWidth/width,CustomPage.MaxScale/scale));
                    block.Width=width*factor;block.Scale=scale*factor;
                    block.X=Math.Min(block.X!.Value,CustomPage.CanvasWidth-block.Width.Value);Update();
                };
                holder.Children.Add(drag);holder.Children.Add(size);holder.Children.Add(corner);canvas.Children.Add(holder);
            }
        }
        void Changed(){if(loading)return;dirty=true;Preview();}
        title.TextChanged+=(_,_)=>{page.Title=title.Text;Changed();};

        TextBox Field(string name,string value,Action<string> set,bool multiline=false)
        {
            var box=UI.Input(name,value);box.ToolTip=name;box.Margin=new(0,4,0,0);box.MaxLength=CustomPage.MaxText;
            if(multiline){box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;box.MinHeight=70;box.MaxHeight=180;box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;box.VerticalContentAlignment=VerticalAlignment.Top;}
            box.TextChanged+=(_,_)=>{set(box.Text);Changed();};return box;
        }
        void Editors()
        {
            editors.Children.Clear();
            for(int i=0;i<Current().Count;i++)
            {
                int index=i;var block=Current()[i];var content=new StackPanel();
                var header=new DockPanel();
                void Move(int delta){int to=index+delta;if(to<0 || to>=Current().Count)return;(Current()[index],Current()[to])=(Current()[to],Current()[index]);Editors();Changed();}
                var up=UI.Button("↑",()=>Move(-1));UI.Named(up,"Move up");up.IsEnabled=i>0;var down=UI.Button("↓",()=>Move(1));UI.Named(down,"Move down");down.IsEnabled=i<Current().Count-1;
                var tools=UI.Row(up,down,UI.Button("Remove",()=>{Current().RemoveAt(index);Editors();Changed();}));DockPanel.SetDock(tools,Dock.Right);header.Children.Add(tools);
                header.Children.Add(UI.Text(char.ToUpperInvariant(block.Type[0])+block.Type[1..],12,UI.Muted));content.Children.Add(header);
                switch(block.Type)
                {
                    case "app":
                        content.Children.Add(UI.Text("Name",11,UI.Muted));content.Children.Add(Field("App name",block.Text,v=>block.Text=v));
                        content.Children.Add(UI.Text(block.Path.Length>0?block.Path:"No app chosen",11,UI.Muted));
                        var pick=UI.Button("Choose app…",()=>
                        {
                            var dialog=new OpenFileDialog{Filter="Apps and shortcuts (*.exe;*.lnk)|*.exe;*.lnk",DereferenceLinks=false,InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)};
                            if(dialog.ShowDialog(window)!=true)return;
                            if(!CustomPage.IsAppPath(dialog.FileName)){status.Text=Localization.Extra("Choose an .exe or a shortcut stored on this computer.");return;}
                            block.Path=dialog.FileName;if(block.Text.Length==0)block.Text=Path.GetFileNameWithoutExtension(dialog.FileName);Editors();Changed();
                        });
                        pick.HorizontalAlignment=HorizontalAlignment.Left;pick.Margin=new(0,6,0,0);content.Children.Add(pick);break;
                    case "greeting":content.Children.Add(UI.Text("Your name (optional)",11,UI.Muted));content.Children.Add(Field("Name",block.Text,v=>block.Text=v));break;
                    case "heading":content.Children.Add(Field("Heading",block.Text,v=>block.Text=v));break;
                    case "text":content.Children.Add(Field("Text",block.Text,v=>block.Text=v,true));break;
                    case "link":
                        content.Children.Add(UI.Text("Button label",11,UI.Muted));content.Children.Add(Field("Button label",block.Text,v=>block.Text=v));
                        content.Children.Add(UI.Text("Web address (http or https)",11,UI.Muted));content.Children.Add(Field("Web address",block.Url,v=>block.Url=v.Trim()));break;
                    case "checklist":
                        content.Children.Add(UI.Text("One item per line",11,UI.Muted));
                        content.Children.Add(Field("Checklist items",string.Join("\n",block.Items),v=>block.Items=v.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).Take(CustomPage.MaxItems).ToList(),true));break;
                    case "countdown":
                        content.Children.Add(UI.Text("Label",11,UI.Muted));content.Children.Add(Field("Countdown label",block.Text,v=>block.Text=v));
                        content.Children.Add(UI.Text("Date (YYYY-MM-DD)",11,UI.Muted));content.Children.Add(Field("Countdown date",block.Date,v=>block.Date=v.Trim()));break;
                    case "image":
                        var choose=UI.Button(block.Data.Length>0?"Replace picture…":"Choose picture…",()=>
                        {
                            var dialog=new OpenFileDialog{Filter="Pictures (*.png;*.jpg;*.jpeg;*.gif;*.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp"};
                            if(dialog.ShowDialog(window)!=true)return;
                            try
                            {
                                if(new FileInfo(dialog.FileName).Length>CustomPage.MaxImageBytes){status.Text=Localization.Extra("Choose a picture of 2 MB or less.");return;}
                                string data=Convert.ToBase64String(File.ReadAllBytes(dialog.FileName));
                                if(CustomPageView.Picture(data)==null){status.Text=Localization.Extra("This picture could not be read.");return;}
                                block.Data=data;Editors();Changed();
                            }
                            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text=ex.Message;}
                        });
                        choose.HorizontalAlignment=HorizontalAlignment.Left;choose.Margin=new(0,6,0,0);content.Children.Add(choose);break;
                }
                editors.Children.Add(new Border{Child=content,Padding=new(12),Margin=new(0,0,0,10),CornerRadius=new(10),BorderThickness=new(1),BorderBrush=UI.Brush("#2A2F39"),Background=UI.Brush("#16191F")});
            }
        }
        bool Save()
        {
            page.Title=title.Text;
            var invalid=page.Blocks.Concat(page.HoverBlocks).FirstOrDefault(b=>b.Type=="link" && !CustomPage.IsWebLink(b.Url) || b.Type=="countdown" && !CustomPage.TryDate(b.Date,out _) || b.Type=="app" && !CustomPage.IsAppPath(b.Path));
            if(invalid!=null){status.Text=invalid.Type=="link"?Localization.Extra("Enter a complete http or https address for every link."):invalid.Type=="app"?Localization.Extra("Choose an app for every shortcut."):Localization.Extra("Enter every countdown date as YYYY-MM-DD.");if(page.HoverBlocks.Contains(invalid)!=hover)status.Text+=" Check the "+(hover?"opened":"hover")+" view.";return false;}
            var dialog=new SaveFileDialog{Filter=CustomPage.FileFilter,DefaultExt=CustomPage.Extension,FileName=string.Concat(page.Title.Split(Path.GetInvalidFileNameChars()))};
            if(dialog.ShowDialog(window)!=true)return false;
            try
            {
                string json=page.Serialize();
                if(System.Text.Encoding.UTF8.GetByteCount(json)>CustomPage.MaxFileBytes){status.Text=Localization.Extra("This page is too large (8 MB maximum). Use smaller pictures.");return false;}
                File.WriteAllText(dialog.FileName,json);dirty=false;status.Text=Localization.Extra("Saved. In OpenScape, open Settings > Widgets & tools > Custom pages > Import.");return true;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text="Could not save: "+ex.Message;return false;}
        }
        bool Discard()
        {
            if(!dirty)return true;
            var answer=MessageBox.Show(window,Localization.Extra("Save the changes to this page?"),"OpenScape Page Creator",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
            return answer==MessageBoxResult.No || answer==MessageBoxResult.Yes && Save();
        }
        void Show(CustomPage next){loading=true;page=next;title.Text=page.Title;Editors();loading=false;dirty=false;Preview();}

        var files=UI.Row(
            UI.Button("New page",()=>{if(Discard())Show(new CustomPage());}),
            UI.Button("Open…",()=>
            {
                if(!Discard())return;
                var dialog=new OpenFileDialog{Filter=CustomPage.FileFilter};if(dialog.ShowDialog(window)!=true)return;
                try{Show(CustomPage.Read(dialog.FileName));status.Text="Opened "+Path.GetFileName(dialog.FileName);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){status.Text=ex.Message;}
            }),
            UI.Button("Save page…",()=>Save(),true));
        // Each view has its own zones.
        Button opened=null!,hovered=null!;
        void Mode(bool value)
        {
            hover=value;selected=null;
            opened.Opacity=hover?.5:1;hovered.Opacity=hover?1:.5;
            loading=true;Editors();loading=false;Preview();
        }
        opened=UI.Button("Opened view",()=>Mode(false));hovered=UI.Button("Hover view",()=>Mode(true));hovered.Opacity=.5;
        var modes=UI.Row(opened,hovered);modes.Margin=new(0,10,0,0);
        var adds=new WrapPanel{Margin=new(0,8,0,8)};
        foreach(string type in CustomPage.Types)
        {
            string kind=type;var add=UI.Button("+ "+char.ToUpperInvariant(kind[0])+kind[1..],()=>
            {
                if(Current().Count>=CustomPage.MaxBlocks){status.Text=$"A page holds up to {CustomPage.MaxBlocks} blocks.";return;}
                Current().Add(new PageBlock{Type=kind,Date=kind=="countdown"?DateTime.Today.AddDays(7).ToString("yyyy-MM-dd"):""});Editors();Changed();
            });
            add.Margin=new(0,0,6,6);adds.Children.Add(add);
        }
        var top=new StackPanel();top.Children.Add(files);var label=UI.Text("Page title",11,UI.Muted);label.Margin=new(0,10,0,4);top.Children.Add(label);top.Children.Add(title);top.Children.Add(modes);top.Children.Add(adds);
        var left=new DockPanel{Margin=new(20,18,12,10)};DockPanel.SetDock(top,Dock.Top);left.Children.Add(top);left.Children.Add(new ScrollViewer{Content=editors,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var island=new Border{Width=400,Background=Brushes.Black,CornerRadius=new(26),Padding=new(18),Margin=new(8,18,20,10),VerticalAlignment=VerticalAlignment.Top,Child=new ScrollViewer{Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=540}};
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(428)});grid.RowDefinitions.Add(new());grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        grid.Children.Add(left);Grid.SetColumn(island,1);grid.Children.Add(island);status.Margin=new(20,0,20,14);Grid.SetRow(status,1);Grid.SetColumnSpan(status,2);grid.Children.Add(status);
        window.Content=grid;window.Closing+=(_,e)=>e.Cancel=!Discard();
        Editors();Preview();return window;
    }
    private static Thumb Handle(Cursor cursor,string border,string fill)
    {
        var face=new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BorderThicknessProperty,new Thickness(1));
        face.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        face.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        return new Thumb{Cursor=cursor,BorderBrush=UI.Brush(border),Background=UI.Brush(fill),Template=new ControlTemplate(typeof(Thumb)){VisualTree=face}};
    }
}
