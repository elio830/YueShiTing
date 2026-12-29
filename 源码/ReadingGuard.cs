using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Journal.UI;

namespace Journal
{
    // One instance per list. A late search result must not replace the button under
    // a finger, steal keyboard focus, or interrupt an IME composition in the filter.
    internal sealed class ReadingGuard
    {
        internal readonly Button Reveal;
        readonly FrameworkElement surface;
        Action latest;
        bool browsing;
        Point? lastPosition;

        internal ReadingGuard(FrameworkElement surface)
        {
            this.surface=surface;
            Reveal=Small("更新结果",Apply);
            Reveal.Visibility=Visibility.Collapsed;
            Reveal.ToolTip="已保留你正在看的列表。点击查看最新结果，当前筛选会保留。";
            surface.PreviewMouseDown+=(s,e)=>browsing=true;
            surface.PreviewMouseWheel+=(s,e)=>browsing=true;
            surface.PreviewTouchDown+=(s,e)=>browsing=true;
            surface.PreviewKeyDown+=(s,e)=>browsing=true;
            // A stationary cursor can be above an appearing list without any user input.
            surface.PreviewMouseMove+=(s,e)=>{
                Point here=e.GetPosition(null);
                if(lastPosition.HasValue && (here-lastPosition.Value).LengthSquared>4)browsing=true;
                lastPosition=here;
            };
        }

        internal bool Reading => browsing || surface.IsKeyboardFocusWithin || surface.IsMouseCaptureWithin;

        internal void Present(Action show,bool hasRows)
        {
            if(hasRows && Reading)
            {
                latest=show;
                Reveal.Visibility=Visibility.Visible;
                return;
            }
            Reset();
            show();
        }

        internal void Reset()
        {
            latest=null;
            lastPosition=null;
            browsing=false;
            Reveal.Visibility=Visibility.Collapsed;
        }

        void Apply()
        {
            var show=latest;
            Reset();
            show?.Invoke();
        }
    }
}
