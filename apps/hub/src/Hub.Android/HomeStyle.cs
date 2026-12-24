using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace HubApp;

internal static class HomeStyle
{
    internal static readonly Color Ink = Color.ParseColor("#16263E");
    internal static readonly Color Muted = Color.ParseColor("#455872");
    internal static readonly Color Accent = Color.ParseColor("#2354C6");

    internal static GradientDrawable Surface(Context context, Color color, int radius)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(ScreenRenderer.Dp(context, radius));
        return shape;
    }

    internal static LinearLayout Card(Context context)
    {
        int gap = ScreenRenderer.Dp(context, 8);
        var box = new LinearLayout(context) { Orientation = Orientation.Vertical };
        box.Background = Surface(context, Color.White, 20);
        box.SetPadding(2 * gap, 2 * gap, 2 * gap, 2 * gap);
        box.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent) { BottomMargin = gap * 2 };
        return box;
    }

    internal static TextView Label(Context context, string title, int size, bool bold = false)
    {
        var view = new TextView(context) { Text = title, TextSize = size };
        view.SetTextColor(bold ? Ink : Muted);
        if (bold) view.SetTypeface(null, TypefaceStyle.Bold);
        view.SetPadding(0, 0, 0, ScreenRenderer.Dp(context, 8));
        return view;
    }

    internal static Button ActionButton(Context context, string title, bool primary = false)
    {
        var button = new Button(context) { Text = title, TextSize = 15 };
        button.SetAllCaps(false);
        button.SetMinHeight(ScreenRenderer.Dp(context, 48));
        var states = new StateListDrawable();
        states.AddState([-Android.Resource.Attribute.StateEnabled], Surface(context, Color.ParseColor("#E4E9EF"), 14));
        states.AddState([Android.Resource.Attribute.StatePressed], Surface(context, Color.ParseColor(primary ? "#153B91" : "#CDDCFF"), 14));
        states.AddState([Android.Resource.Attribute.StateFocused], Surface(context, Color.ParseColor(primary ? "#153B91" : "#CDDCFF"), 14));
        states.AddState([], Surface(context, primary ? Accent : Color.ParseColor("#EAF0FF"), 14));
        button.Background = states;
        button.SetTextColor(new Android.Content.Res.ColorStateList(
            [[-Android.Resource.Attribute.StateEnabled], []], [Muted.ToArgb(), (primary ? Color.White : Accent).ToArgb()]));
        int pad = ScreenRenderer.Dp(context, 12);
        button.SetPadding(pad, pad, pad, pad);
        return button;
    }
}
