using System;
using System.Windows;
using System.Windows.Controls;

namespace OpenScape;

// A canvas that is as tall as its lowest element, so a page can be scrolled.
internal sealed class PageCanvas:Canvas
{
    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);
        double bottom=0;
        foreach(UIElement child in InternalChildren)
        {
            double top=GetTop(child);bottom=Math.Max(bottom,(double.IsNaN(top)?0:top)+child.DesiredSize.Height);
        }
        return new Size(double.IsNaN(Width)?CustomPage.CanvasWidth:Width,bottom);
    }
}
