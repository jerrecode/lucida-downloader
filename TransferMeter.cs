using Avalonia.Controls.Templates;
using Avalonia.Data;

namespace LucidaDownloader;

sealed class TransferMeter : Control
{
    static readonly IBrush Active = Brush.Parse("#22BCAB"), Waiting = Brush.Parse("#DAA045"),
        Good = Brush.Parse("#46BF83"), Bad = Brush.Parse("#ED6E76"), Neutral = Brush.Parse("#8296B3"),
        Track = Brush.Parse("#487C91AB"), Glint = Brush.Parse("#99FFFFFF");
    static readonly Pen Stripe = new(Glint,2);
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(70) };
    Job? observed;
    bool mounted;
    public TransferMeter()
    {
        Height = 6;
        pulse.Tick += (_,_)=>InvalidateVisual();
        AttachedToVisualTree += (_,_)=>{ mounted=true; Observe(DataContext as Job); };
        DetachedFromVisualTree += (_,_)=>{ mounted=false; Observe(null); };
        DataContextChanged += (_,_)=> { if(mounted) Observe(DataContext as Job); };
    }
    void Observe(Job? next)
    {
        if(observed!=null)observed.PropertyChanged-=Refresh;
        observed=next;
        if(next!=null)next.PropertyChanged+=Refresh;
        Refresh(null,null);
    }
    void Refresh(object? sender, System.ComponentModel.PropertyChangedEventArgs? e)
    {
        if (observed?.State=="Downloading") { if(!pulse.IsEnabled)pulse.Start(); }
        else pulse.Stop();
        InvalidateVisual();
    }
    public override void Render(DrawingContext dc)
    {
        if(observed is not Job j)return;
        var width=Bounds.Width;
        var ratio=j.State=="Completed"?1:j.Size>0?Math.Clamp((double)j.Done/j.Size,0,1):0;
        var brush=j.State switch {
            "Downloading" or "Finalizing"=>Active, "Completed"=>Good, "Failed"=>Bad,
            "Paused" or "Retrying"=>Waiting, _=>Neutral
        };
        dc.DrawRectangle(Track,null,new Rect(0,0,width,6),3,3);
        if(width<=0)return;
        if(j.Size<=0 && j.State=="Downloading")
        {
            var pos=(Environment.TickCount64%1800)/1800.0;
            dc.DrawRectangle(brush,null,new Rect(width*0.75*(1-Math.Abs(2*pos-1)),0,width*.25,6),3,3);
            return;
        }
        var fill=width*ratio;
        if(fill<=0){dc.DrawRectangle(brush,null,new Rect(0,0,5,6),2,2); return;}
        dc.DrawRectangle(brush,null,new Rect(0,0,fill,6),3,3);
        if(j.State!="Downloading")return;
        using var clip=dc.PushClip(new Rect(0,0,fill,6));
        for(double x=Environment.TickCount64/55%14-14; x<fill; x+=14)
            dc.DrawLine(Stripe,new Point(x,6),new Point(x+4,0));
    }
    public static DataGridTemplateColumn Column()
    {
        return new DataGridTemplateColumn {
            Header="Transfer", Width=new DataGridLength(184),MinWidth=150,SortMemberPath="State",
            CellTemplate=new FuncDataTemplate<Job>((_,_)=>{
                var label=new TextBlock { FontSize=12 };
                label.Bind(TextBlock.TextProperty,new Binding(nameof(Job.LiveStatus)));
                return new StackPanel { Margin=new Thickness(9,0),VerticalAlignment=VerticalAlignment.Center,
                    Spacing=4,Children={label,new TransferMeter()} };
            },true)
        };
    }
}
