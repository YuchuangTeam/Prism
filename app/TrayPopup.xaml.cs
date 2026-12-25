using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace Prism;

internal partial class TrayPopup : Window {
    readonly Action<string> choose;
    readonly Button[] items;
    bool closing;
    public TrayPopup(bool dark,Action<string> choose){
        InitializeComponent();
        this.choose=choose;
        if(dark){
            Resources["Surface"]=new SolidColorBrush(Color.FromRgb(35,36,40));
            Resources["Ink"]=new SolidColorBrush(Color.FromRgb(237,238,242));
            Resources["Line"]=new SolidColorBrush(Color.FromRgb(57,59,64));
            Resources["Hover"]=new SolidColorBrush(Color.FromRgb(52,54,59));
        }
        items=Options.Children.OfType<Button>().ToArray();
        if(English)foreach(var item in items)item.Content=item.Tag switch{
            "new"=>"New chat","open"=>"Open Prism","settings"=>"Settings","quit"=>"Quit Prism",_=>item.Content
        };
        Deactivated+=(_,_)=>Dismiss();
        Closed+=(_,_)=>closing=true;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;Dismiss();return;}
            if(e.Key is not (Key.Up or Key.Down or Key.Home or Key.End))return;
            int index=Array.FindIndex(items,b=>b.IsKeyboardFocused);
            int next=e.Key switch{
                Key.Home=>0,Key.End=>items.Length-1,
                Key.Up=>index<=0?items.Length-1:index-1,
                _=>(index+1)%items.Length
            };
            items[next].Focus();e.Handled=true;
        };
        PreviewMouseDown+=(_,e)=>{if(e.OriginalSource==this)Dismiss();};
    }
    void Dismiss(){
        if(closing)return;
        closing=true;Close();
    }
    void Pick(object sender,RoutedEventArgs e){
        if(e.OriginalSource is not Button{Tag:string name})return;
        Dismiss();choose(name);
    }
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr handle);
    internal static System.Drawing.Point Location(System.Drawing.Rectangle area,System.Drawing.Point cursor,int width,int height,int margin){
        int x=Math.Clamp(cursor.X-width+margin+20,area.Left-margin,Math.Max(area.Left-margin,area.Right-width+margin));
        int top=cursor.Y-height+margin-4;
        if(top<area.Top-margin)top=cursor.Y-margin+4;
        return new(x,Math.Clamp(top,area.Top-margin,Math.Max(area.Top-margin,area.Bottom-height+margin)));
    }
    public void Open(System.Drawing.Point cursor){
        var area=Forms.Screen.FromPoint(cursor).WorkingArea;
        void Place(){
            if(closing)return;
            var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            var point=Location(area,cursor,(int)Math.Ceiling(ActualWidth*scale),(int)Math.Ceiling(ActualHeight*scale),(int)(11*scale));
            SetWindowPos(new WindowInteropHelper(this).Handle,IntPtr.Zero,point.X,point.Y,0,0,0x0015);
        }
        DpiChanged+=(_,_)=>Dispatcher.InvokeAsync(Place);
        Loaded+=(_,_)=>Place();
        Show();Place();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Activate();
    }
}
