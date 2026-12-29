using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace OpenScape;

// The "Home" page of the island: clock, weather, sound, brightness, notes, Bluetooth and tasks at a glance.
internal sealed class HomeDashboard : Grid
{
    private sealed record OutputChoice(string Id,string Name){public override string ToString()=>Name;}
    private readonly App app;
    private readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromSeconds(1)};
    private readonly DispatcherTimer noteSave=new(){Interval=TimeSpan.FromMilliseconds(400)};
    private readonly DispatcherTimer brightnessWrite=new(){Interval=TimeSpan.FromMilliseconds(180)};
    private readonly TextBlock time=UI.Text("",28),day=UI.Text("",11,UI.Muted),temperature=UI.Text("",18),range=UI.Text("",11,UI.Muted);
    private readonly Slider volume=new(){Minimum=0,Maximum=100,Height=24},brightness=new(){Minimum=0,Maximum=100,Height=24,IsEnabled=false};
    private readonly ComboBox outputs=new(){Margin=new(0,10,0,8)};
    private readonly TextBox note;
    private readonly StackPanel devices=new(),tasks=new();
    private readonly Border[] cards;
    private bool syncing;
    private int columns;

    internal HomeDashboard(App app)
    {
        this.app=app;
        time.FontWeight=FontWeights.Bold;Typography.SetNumeralAlignment(time,FontNumeralAlignment.Tabular);
        UI.Named(volume,"Volume");UI.Named(brightness,"Brightness");

        note=UI.Input("Quick note",app.Productivity.Note);
        note.AcceptsReturn=true;note.TextWrapping=TextWrapping.Wrap;note.Height=140;note.MaxLength=50000;
        note.VerticalContentAlignment=VerticalAlignment.Top;note.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        note.TextChanged+=(_,_)=>{if(syncing)return;app.Productivity.Note=note.Text;noteSave.Stop();noteSave.Start();};
        note.LostKeyboardFocus+=(_,_)=>SaveNote();
        noteSave.Tick+=(_,_)=>SaveNote();

        volume.ValueChanged+=(_,_)=>{if(!syncing)app.Audio.SetVolume(volume.Value/100);};
        brightness.ValueChanged+=(_,_)=>{if(syncing)return;brightnessWrite.Stop();brightnessWrite.Start();};
        brightnessWrite.Tick+=(_,_)=>{brightnessWrite.Stop();byte level=(byte)Math.Round(brightness.Value);Task.Run(()=>WriteBrightness(level));};
        outputs.SelectionChanged+=(_,_)=>{if(!syncing && outputs.SelectedItem is OutputChoice choice)app.Audio.SetOutput(choice.Id);};
        outputs.DropDownOpened+=(_,_)=>LoadOutputs();

        var mic=UI.Button("Mic",()=>app.Audio.ToggleMicrophoneMute());mic.ToolTip=Localization.Extra("Mute or unmute the microphone");
        var mute=UI.Button("Mute",()=>app.Audio.ToggleMute());
        var lockButton=UI.Button("Lock",()=>LockWorkStation());
        var actions=new WrapPanel();
        foreach(var button in new[]{mute,mic,lockButton}){button.Margin=new(0,0,6,6);button.Padding=new(10,5,10,5);actions.Children.Add(button);}

        var bluetoothSettings=UI.Button("Settings",()=>Open("ms-settings:bluetooth"));bluetoothSettings.Margin=new(0,8,6,0);
        var refresh=UI.Button("Refresh",()=>_=LoadDevices());refresh.Margin=new(0,8,0,0);
        var deviceScroll=UI.Scroll(devices);deviceScroll.Height=108;deviceScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;deviceScroll.Tag="panel-content-scroll";
        var taskScroll=UI.Scroll(tasks);taskScroll.Height=140;taskScroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;taskScroll.Tag="panel-content-scroll";

        cards=new[]
        {
            UI.Card("Today",time,day,temperature,range),
            UI.Card("Sound and display",UI.Caption("Volume",11,UI.Muted),volume,UI.Caption("Brightness",11,UI.Muted),brightness,outputs,actions),
            UI.Card("Notes",note),
            UI.Card("Bluetooth",deviceScroll,UI.Row(bluetoothSettings,refresh)),
            UI.Card("Tasks",taskScroll),
        };
        foreach(var card in cards){card.Padding=new(12);card.Margin=new(0,0,8,8);Children.Add(card);}

        temperature.Margin=new(0,14,0,2);
        SizeChanged+=(_,e)=>{if(e.WidthChanged)Arrange(e.NewSize.Width);};
        Arrange(700);
        tick.Tick+=(_,_)=>Refresh();
        IsVisibleChanged+=(_,_)=>
        {
            app.Weather.SetVisible(this,IsVisible);
            if(IsVisible){LoadOutputs();_=LoadDevices();_=LoadBrightness();LoadTasks();Refresh();tick.Start();}
            else{tick.Stop();SaveNote();}
        };
        Unloaded+=(_,_)=>{tick.Stop();app.Weather.SetVisible(this,false);SaveNote();};
    }

    // Three columns when the island is wide enough, two or one on small screens.
    private void Arrange(double width)
    {
        int wanted=width>=620?3:width>=400?2:1;
        if(wanted==columns)return;columns=wanted;
        ColumnDefinitions.Clear();RowDefinitions.Clear();
        for(int i=0;i<columns;i++)ColumnDefinitions.Add(new());
        for(int i=0;i<(cards.Length+columns-1)/columns;i++)RowDefinitions.Add(new(){Height=GridLength.Auto});
        for(int i=0;i<cards.Length;i++){SetColumn(cards[i],i%columns);SetRow(cards[i],i/columns);}
    }

    private void Refresh()
    {
        var now=DateTimeOffset.Now;
        var culture=new System.Globalization.CultureInfo(Localization.Language=="fr"?"fr-FR":"en-US");
        time.Text=now.ToString("HH:mm:ss");day.Text=now.ToString("dddd d MMMM",culture);
        var weather=app.Weather.Saved(app.Settings);
        temperature.Text=weather==null?"—":$"{weather.Temperature:0}° {Localization.Extra(WeatherService.Condition(weather.Code))}";
        range.Text=weather==null?Localization.Extra("Choose a city in Settings"):$"H {weather.High:0}°  L {weather.Low:0}°";
        syncing=true;
        volume.IsEnabled=app.Audio.Available;
        if(!volume.IsMouseCaptureWithin)volume.Value=app.Audio.Volume*100;
        if(!note.IsKeyboardFocusWithin && note.Text!=app.Productivity.Note)note.Text=app.Productivity.Note;
        syncing=false;
    }

    private void SaveNote()
    {
        if(!noteSave.IsEnabled)return;
        noteSave.Stop();app.Productivity.Save();
    }

    private void LoadOutputs()
    {
        syncing=true;
        var list=app.Audio.Outputs().Select(o=>new OutputChoice(o.Id,o.Name)).ToList();
        outputs.ItemsSource=list;
        outputs.SelectedItem=list.FirstOrDefault(o=>o.Id==app.Audio.DefaultOutputId);
        syncing=false;
    }

    private void LoadTasks()
    {
        tasks.Children.Clear();
        foreach(var task in app.Productivity.Tasks.Where(t=>!t.Done).Take(20).ToArray())
        {
            var box=new CheckBox{Content=new TextBlock{Text=task.Text,TextTrimming=TextTrimming.CharacterEllipsis},Margin=new(0,0,0,7)};
            UI.Named(box,task.Text);
            box.Checked+=(_,_)=>{task.Done=true;app.Productivity.Save();LoadTasks();};
            tasks.Children.Add(box);
        }
        if(tasks.Children.Count==0)tasks.Children.Add(UI.Caption("No pending tasks.",12,UI.Muted));
    }

    private bool loadingDevices;
    private async Task LoadDevices()
    {
        if(loadingDevices)return;loadingDevices=true;
        try
        {
            var found=new System.Collections.Generic.Dictionary<string,bool>(StringComparer.CurrentCultureIgnoreCase);
            foreach(var info in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
            {
                using var device=await BluetoothDevice.FromIdAsync(info.Id);
                if(device!=null && info.Name.Length>0)found[info.Name]=device.ConnectionStatus==BluetoothConnectionStatus.Connected;
            }
            foreach(var info in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
            {
                using var device=await BluetoothLEDevice.FromIdAsync(info.Id);
                if(device!=null && info.Name.Length>0)found[info.Name]=device.ConnectionStatus==BluetoothConnectionStatus.Connected || found.GetValueOrDefault(info.Name);
            }
            devices.Children.Clear();
            foreach(var pair in found.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key))
            {
                var name=new TextBlock{Text=pair.Key,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12};
                var state=UI.Text(pair.Value?"Connected":"Not connected",10,UI.Muted);
                var row=new StackPanel{Margin=new(0,0,0,8),Opacity=pair.Value?1:.65};row.Children.Add(name);row.Children.Add(state);devices.Children.Add(row);
            }
            if(found.Count==0)devices.Children.Add(UI.Caption("No paired device.",12,UI.Muted));
        }
        catch(Exception ex)
        {
            app.Store.Log(ex);devices.Children.Clear();devices.Children.Add(UI.Caption("Bluetooth unavailable.",12,UI.Muted));
        }
        finally{loadingDevices=false;}
    }

    // Built-in screens only: most external monitors do not expose brightness to Windows.
    private async Task LoadBrightness()
    {
        int? level=await Task.Run(ReadBrightness);
        syncing=true;
        brightness.IsEnabled=level!=null;
        if(level!=null && !brightness.IsMouseCaptureWithin)brightness.Value=level.Value;
        brightness.ToolTip=level==null?Localization.Extra("Brightness is not adjustable on this screen"):null;
        syncing=false;
    }

    private static int? ReadBrightness()
    {
        try
        {
            using var query=new ManagementObjectSearcher(@"root\WMI","SELECT CurrentBrightness FROM WmiMonitorBrightness");
            using var results=query.Get();
            foreach(ManagementObject monitor in results)using(monitor)return Convert.ToInt32(monitor["CurrentBrightness"]);
        }
        catch(Exception ex) when(ex is ManagementException or COMException or UnauthorizedAccessException){}
        return null;
    }

    private static void WriteBrightness(byte level)
    {
        try
        {
            using var query=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightnessMethods");
            using var results=query.Get();
            foreach(ManagementObject monitor in results)using(monitor)monitor.InvokeMethod("WmiSetBrightness",new object[]{1u,level});
        }
        catch(Exception ex) when(ex is ManagementException or COMException or UnauthorizedAccessException){}
    }

    private void Open(string target)
    {
        try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}
        catch(Exception ex){app.Store.Log(ex);}
    }

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();
}
