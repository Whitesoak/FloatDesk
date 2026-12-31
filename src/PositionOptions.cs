using System;

namespace FloatDesk
{
    // Fractions of the available travel, so both edges remain reachable
    // when the panel is resized or the cursor moves to another monitor.
    public sealed class PositionOptions
    {
        public double TriggerX = 1, TriggerY = 1, PanelX = 1, PanelY = 1;

        public PositionOptions Copy() { return (PositionOptions)MemberwiseClone(); }
        internal bool AtClock { get { return TriggerX == 1 && TriggerY == 1; } }
        internal bool IsDefault { get { return AtClock && PanelX == 1 && PanelY == 1; } }

        static double Clamp(double n)
        {
            return double.IsNaN(n) || double.IsInfinity(n) ? 1 : Math.Max(0, Math.Min(1,n));
        }

        internal void Normalize()
        {
            TriggerX = Clamp(TriggerX);
            TriggerY = Clamp(TriggerY);
            PanelX = Clamp(PanelX);
            PanelY = Clamp(PanelY);
        }

        static Box Place(Box area, int width, int height, double x, double y)
        {
            width = Math.Min(width,area.Width);
            height = Math.Min(height,area.Height);
            int left = area.Left + (int)Math.Round((area.Width-width)*x);
            int top = area.Top + (int)Math.Round((area.Height-height)*y);
            return new Box { Left=left, Top=top, Right=left+width, Bottom=top+height };
        }

        internal Box Panel(Desktop desk, double width, double height)
        {
            return Place(desk.Work,desk.Px(width),desk.Px(height),PanelX,PanelY);
        }

        internal Box Trigger(Desktop desk)
        {
            return Place(desk.Screen,desk.Px(96),desk.Px(24),TriggerX,TriggerY);
        }

        internal bool Hot(Desktop desk, Pixel p)
        {
            return AtClock ? desk.Hot(p) : Trigger(desk).Has(p);
        }

        internal Pixel Origin(Desktop desk)
        {
            if (AtClock) return new Pixel(desk.Clock.Left+desk.Clock.Width/2,desk.Screen.Bottom-desk.Px(4));
            var trigger = Trigger(desk);
            return new Pixel(trigger.Left+trigger.Width/2,trigger.Top+trigger.Height/2);
        }

        internal void Move(bool trigger, Desktop desk, Box panel, double left, double top)
        {
            var area = trigger ? desk.Screen : desk.Work;
            var item = trigger ? Trigger(desk) : panel;
            if (area.Width > item.Width)
            {
                double x = Clamp((left-area.Left)/(area.Width-item.Width));
                if (trigger) TriggerX = x;
                else PanelX = x;
            }
            if (area.Height > item.Height)
            {
                double y = Clamp((top-area.Top)/(area.Height-item.Height));
                if (trigger) TriggerY = y;
                else PanelY = y;
            }
        }
    }
}
