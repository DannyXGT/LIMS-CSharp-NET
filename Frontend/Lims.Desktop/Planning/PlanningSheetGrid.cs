using Lims.Contracts.Planning;
using Lims.DesignSystem.Controls;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using System.Runtime.CompilerServices;

namespace Lims.Desktop.Planning;

/// <summary>Native virtualized rows with rectangular cell selection and a frozen JOB column.</summary>
public sealed class PlanningSheetGrid : Grid
{
    public PlanningSheetModel Model{get;}=new();
    public Func<int,string,string?>? CellForegroundResource {get;set;}
    public Func<int,(string Background,string Foreground)?>? RowTone {get;set;}
    public Func<int,double?>? ProgressValue {get;set;}
    public Func<int,string?>? ProgressColor {get;set;}
    public bool RespectHandledEnter {get;init;}
    public bool OpenFromAnyCell {get;init;}
    public bool SingleCellContextSelection {get;init;}
    private readonly double _rowHeight,_headerHeight,_fontSize;private readonly string? _headerColor;
    public bool AllowColumnLayout{get;set;}
    public bool ShowHeaderFilters {get;set;}=true;
    public bool ShowHeaderSort {get;set;}=true;
    public void SetInteractionEnabled(bool enabled){_rows.IsEnabled=enabled;_header.IsHitTestVisible=enabled;}
    private readonly ListView _rows=new(){SelectionMode=ListViewSelectionMode.None,IsItemClickEnabled=false,Padding=new Thickness(0),BorderThickness=new Thickness(0),IsTabStop=true,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly StackPanel _header=new(){Orientation=Orientation.Horizontal};
    private readonly ScrollViewer _horizontal;
    private ScrollViewer? _vertical;
    private readonly Dictionary<ListViewItem,Grid> _realized=[];
    private sealed class LayoutStamp{public int Version;}
    private readonly ConditionalWeakTable<Grid,LayoutStamp> _layouts=new();
    private int _columnVersion;
    private readonly DispatcherTimer _autoScroll=new(){Interval=TimeSpan.FromMilliseconds(16)};
    private readonly TranslateTransform _frozenTranslation=new();
    private readonly Canvas _focusLayer=new(){IsHitTestVisible=false};
    private readonly Border _focusCell=new(){IsHitTestVisible=false,BorderThickness=new(2),Visibility=Visibility.Collapsed};
    private readonly RectangleGeometry _focusClip=new();
    private bool _pointerDirty,_frameListening;
    private (int Top,int Left,int Bottom,int Right) _paintedRange=(-1,-1,-1,-1);
    private SheetCell _paintedActive=new(-1,-1);
    public long SelectionCellWrites{get;private set;}
    public long SelectionFrames{get;private set;}
    public int RealizedRows=>_realized.Count;
    public long CreatedCells{get;private set;}
    private bool _dragging,_shiftPressed;private Point _pointer,_dragOrigin;
    public event Action? SelectionChanged;
    public event Func<Task>? CopyRequested;
    public event Func<Task>? PasteRequested;
    public event Func<Task>? OpenRequested;
    public event Func<int,int,Task>? EditRequested;
    public event Func<string,Task>? SortRequested;
    public event Action<string,FrameworkElement>? FilterRequested;
    public MenuFlyout CellMenu {get;}=new();
    private int FrozenColumns=>Model.Columns.FindIndex(c=>c.Key=="Job")+1;
    private double FrozenWidth=>Model.Columns.Take(FrozenColumns).Sum(c=>c.Width);
    private string _sortKey="Job";
    private bool _descending;
    private HashSet<string> _filtered=[];
    private readonly Dictionary<string,FontIcon> _sortIcons=[];
    private readonly Dictionary<string,LimsIcon> _filterIcons=[];
    private readonly SolidColorBrush _selectionBackground=SelectionBackground();
    public void SetSort(string key,bool descending){_sortKey=key;_descending=descending;UpdateHeader();}
    public void SetFilters(IEnumerable<string> keys){_filtered=keys.ToHashSet();UpdateHeader();}
    private void UpdateHeader()
    {
        foreach(var (key,icon) in _sortIcons){icon.Glyph=_descending?"\uE70D":"\uE70E";icon.Visibility=ShowHeaderSort&&key==_sortKey?Visibility.Visible:Visibility.Collapsed;}
        foreach(var (key,icon) in _filterIcons)icon.Foreground=PlanningUi.Brush(_filtered.Contains(key)?"LimsAccentBrush":"LimsTextSecondaryBrush");
    }
    public PlanningSheetGrid(bool readOnly=false,string tableName="Tabla de Consulta de Jobs",double rowHeight=32,double headerHeight=40,double fontSize=12,string? headerColor=null)
    {
        _rowHeight=rowHeight;_headerHeight=headerHeight;_fontSize=fontSize;_headerColor=headerColor;
        var table=PlanningUi.Rows(GridLength.Auto,new(1,GridUnitType.Star));table.RowSpacing=0;
        _header.Height=_headerHeight;_header.Background=(_headerColor is null?PlanningUi.Brush("LimsSurfaceSecondaryBrush"):Color(_headerColor));PlanningUi.Place(table,_header,0);PlanningUi.Place(table,_rows,1);
        _horizontal=new ScrollViewer{Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalContentAlignment=VerticalAlignment.Stretch};Children.Add(_horizontal);
        _focusCell.BorderBrush=PlanningUi.Brush("LimsFocusBrush");_focusLayer.Children.Add(_focusCell);_focusLayer.Clip=_focusClip;Children.Add(_focusLayer);
        _rows.ItemsSource=Model.Rows;
        _rows.ItemsPanel=(ItemsPanelTemplate)XamlReader.Load("<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ItemsStackPanel CacheLength='1' ItemsUpdatingScrollMode='KeepScrollOffset'/></ItemsPanelTemplate>");
        var rowStyle=new Style(typeof(ListViewItem)){BasedOn=(Style)Application.Current.Resources["LimsDataRowStyle"]};
        rowStyle.Setters.Add(new Setter(ListViewItem.MinHeightProperty,_rowHeight));rowStyle.Setters.Add(new Setter(ListViewItem.PaddingProperty,new Thickness(0)));rowStyle.Setters.Add(new Setter(ListViewItem.MarginProperty,new Thickness(0)));rowStyle.Setters.Add(new Setter(ListViewItem.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        rowStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty,_rowHeight));
        rowStyle.Setters.Add(new Setter(ListViewItem.UseSystemFocusVisualsProperty,false));_rows.UseSystemFocusVisuals=false;
        _rows.ItemContainerStyle=rowStyle;
        AutomationProperties.SetName(_rows,tableName);
        _rows.ContainerContentChanging+=ContainerChanging;
        _rows.Loaded+=(_,_)=>{_vertical=Descendant<ScrollViewer>(_rows);if(_vertical is{} scroll)scroll.ViewChanged+=VerticalChanged;Paint();};
        SizeChanged+=(_,_)=>UpdateFocus();
        _horizontal.ViewChanged+=(_,_)=>PinJob();
        AddHandler(PointerMovedEvent,new PointerEventHandler(Moved),true);
        AddHandler(PointerReleasedEvent,new PointerEventHandler((_,e)=>{if(_dragging&&_pointerDirty)ExtendPointer();EndDrag();_rows.ReleasePointerCapture(e.Pointer);}),true);
        PointerCaptureLost+=(_,_)=>EndDrag();
        _autoScroll.Tick+=(_,_)=>AutoScroll();
        _rows.AddHandler(KeyDownEvent,new KeyEventHandler(Key),true);
        _rows.AddHandler(KeyUpEvent,new KeyEventHandler((_,e)=>{if(e.Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift)_shiftPressed=false;}),true);
        _rows.LostFocus+=(_,_)=>_shiftPressed=false;
        _rows.AddHandler(DoubleTappedEvent,new DoubleTappedEventHandler(async(_,e)=>
        {
            EndDrag();
            if(Model.Rows.Count==0)return;
            if(OpenFromAnyCell||Model.Columns[Model.Active.Column].Key=="Job"){if(OpenRequested is{} open)await open();}
            else if(Model.Columns[Model.Active.Column].Editable&&EditRequested is{} edit)await edit(Model.Active.Row,Model.Active.Column);
            e.Handled=true;
        }),true);
        var menu=CellMenu;
        void Item(string title,Func<Task> action){var item=new MenuFlyoutItem{Text=title};item.Click+=async(_,_)=>await action();menu.Items.Add(item);}
        Item("Copiar selección",async()=>{if(CopyRequested is {} action)await action();});
        if(!readOnly)Item("Pegar en celdas editables",async()=>{if(PasteRequested is {} action)await action();});
        Item("Estado del JOB",async()=>{if(OpenRequested is {} action)await action();});
        Item("Seleccionar columna cargada",()=>{Model.SelectColumn(Model.Active.Column);Changed();return Task.CompletedTask;});
        _rows.ContextFlyout=menu;
        RebuildColumns();
        Unloaded+=(_,_)=>{EndDrag();if(_vertical is{} scroll)scroll.ViewChanged-=VerticalChanged;};
    }
    internal static SolidColorBrush Color(string value)
    {
        var n=Convert.ToUInt32(value.TrimStart('#'),16);return new(Windows.UI.Color.FromArgb(255,(byte)(n>>16),(byte)(n>>8),(byte)n));
    }
    private static T? Descendant<T>(DependencyObject root)where T:DependencyObject
    {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T found)return found;if(Descendant<T>(child)is{} nested)return nested;}return null;}
    public void RebuildColumns()
    {
        _columnVersion++;
        _rows.Width=Model.Columns.Sum(c=>c.Width);
        _realized.Clear();_header.Children.Clear();_sortIcons.Clear();_filterIcons.Clear();
        for(int i=0;i<Model.Columns.Count;i++)
        {
            int col=i;var column=Model.Columns[i];
            var head=new Grid{Width=column.Width,Height=_headerHeight,Background=(_headerColor is null?PlanningUi.Brush("LimsSurfaceSecondaryBrush"):Color(_headerColor)),BorderBrush=PlanningUi.Brush("LimsBorderBrush"),BorderThickness=new Thickness(0,0,1,1)};
            if(col<FrozenColumns){head.RenderTransform=_frozenTranslation;Canvas.SetZIndex(head,10);}
            head.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var button=PlanningUi.Button(column.Title,async()=>{if(SortRequested is{} sort)await sort(column.Key);});
            if(!ShowHeaderSort){button.IsHitTestVisible=false;button.IsTabStop=false;AutomationProperties.SetName(button,column.Title);}
            button.Height=_headerHeight;button.MinHeight=0;button.Padding=new Thickness(10,0,4,0);button.CornerRadius=new CornerRadius(0);button.BorderThickness=new Thickness(0);button.Background=(_headerColor is null?PlanningUi.Brush("LimsSurfaceSecondaryBrush"):Color(_headerColor));button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var label=PlanningUi.Text(column.Title,(int)Math.Min(12,_fontSize),true);label.FontSize=Math.Min(12,_fontSize);if(_headerColor is not null)label.Foreground=Color("#d7ecff");label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;label.TextWrapping=TextWrapping.Wrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.MaxLines=2;label.VerticalAlignment=VerticalAlignment.Center;
            var sortIcon=new FontIcon{FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=10,Foreground=PlanningUi.Brush("LimsAccentBrush"),VerticalAlignment=VerticalAlignment.Center};_sortIcons[column.Key]=sortIcon;
            var caption=ConsultationVisuals.Split(label,sortIcon);caption.ColumnSpacing=4;button.Content=caption;AutomationProperties.SetName(button,"Ordenar por "+column.Title);ToolTipService.SetToolTip(button,"Ordenar por "+column.Title+(column.Editable?" (columna editable)":""));head.Children.Add(button);
            if(ShowHeaderFilters)
            {
                var icon=new LimsIcon{Icon=LimsIconKind.Filter,Size=12};_filterIcons[column.Key]=icon;
                var filter=new Button{Content=icon,Width=28,MinWidth=28,MinHeight=_headerHeight,Padding=new Thickness(4),Style=(Style)Application.Current.Resources["LimsIconButtonStyle"]};
                AutomationProperties.SetName(filter,"Filtrar "+column.Title);ToolTipService.SetToolTip(filter,"Filtrar "+column.Title);filter.Click+=(_,_)=>FilterRequested?.Invoke(column.Key,filter);Grid.SetColumn(filter,1);head.Children.Add(filter);
            }
            var flyout=new MenuFlyout();var select=new MenuFlyoutItem{Text="Seleccionar columna cargada"};select.Click+=(_,_)=>{Model.SelectColumn(col);Changed();};flyout.Items.Add(select);button.ContextFlyout=flyout;_header.Children.Add(head);
            if(AllowColumnLayout)
            {
                foreach(var (title,delta) in new[]{("Mover columna a la izquierda",-1),("Mover columna a la derecha",1)})
                {
                    var target=col+delta;var move=new MenuFlyoutItem{Text=title,IsEnabled=column.Key!="Job"&&target>0&&target<Model.Columns.Count};
                    move.Click+=(_,_)=>{var activeKey=Model.Columns[Model.Active.Column].Key;var row=Model.Active.Row;Model.Columns.RemoveAt(col);Model.Columns.Insert(target,column);RebuildColumns();Model.Select(row,Model.Columns.FindIndex(c=>c.Key==activeKey));Changed();};flyout.Items.Add(move);
                }
                var grip=new Border{Width=6,HorizontalAlignment=HorizontalAlignment.Right,Background=new SolidColorBrush(Colors.Transparent),ManipulationMode=ManipulationModes.TranslateX};Grid.SetColumnSpan(grip,2);head.Children.Add(grip);
                AutomationProperties.SetName(grip,"Redimensionar "+column.Title);ToolTipService.SetToolTip(grip,"Arrastra para cambiar el ancho de "+column.Title);
                grip.ManipulationDelta+=(_,e)=>
                {
                    var width=Math.Clamp(Model.Columns[col].Width+(int)Math.Round(e.Delta.Translation.X),70,700);Model.Columns[col]=Model.Columns[col] with{Width=width};head.Width=width;
                    _rows.Width=Model.Columns.Sum(c=>c.Width);
                    foreach(var grid in _realized.Values){grid.Width=_rows.Width;grid.ColumnDefinitions[col].Width=new(width);}PinJob();e.Handled=true;
                };
                grip.ManipulationCompleted+=(_,_)=>RebuildColumns();
            }
        }
        UpdateHeader();
        _rows.ItemTemplate=(DataTemplate)XamlReader.Load($"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid Height='{_rowHeight}' Width='{Model.Columns.Sum(c=>c.Width)}' HorizontalAlignment='Left'/></DataTemplate>");
        Model.Select(Model.Active.Row,Math.Min(Model.Active.Column,Model.Columns.Count-1));
        _rows.UpdateLayout();Paint();
    }
    private void ContainerChanging(ListViewBase sender,ContainerContentChangingEventArgs args)
    {
        if(args.ItemContainer is not ListViewItem item)return;
        if(args.InRecycleQueue){_realized.Remove(item);return;}
        if(item.ContentTemplateRoot is not Grid grid){if(args.Phase==0)args.RegisterUpdateCallback(1,ContainerChanging);return;}
        int row=args.ItemIndex;grid.Tag=row;
        var stamp=_layouts.GetValue(grid,static _=>new LayoutStamp());var build=stamp.Version!=_columnVersion;
        if(build){grid.ColumnDefinitions.Clear();grid.Children.Clear();stamp.Version=_columnVersion;}
        for(int col=0;col<Model.Columns.Count;col++)
        {
            Border cell;TextBlock text;
            if(build)
            {
                CreatedCells++;grid.ColumnDefinitions.Add(new(){Width=new(Model.Columns[col].Width)});
                text=PlanningUi.Text("",(int)_fontSize);text.FontSize=_fontSize;text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;text.VerticalAlignment=VerticalAlignment.Center;
                UIElement content=text;
                if(Model.Columns[col].Key=="Job"&&_rowHeight>=32)
                {
                    var detail=PlanningUi.Text("",10,true);detail.TextWrapping=TextWrapping.NoWrap;detail.TextTrimming=TextTrimming.CharacterEllipsis;
                    content=new StackPanel{Spacing=0,VerticalAlignment=VerticalAlignment.Center,Children={text,detail}};
                }
                if(Model.Columns[col].Key is "DigitizationState" or "Progress" or "Priority"&&!(Model.Columns[col].Key=="Progress"&&ProgressValue is not null))
                {
                    text.FontSize=11;text.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
                    content=new Border{Child=text,CornerRadius=new CornerRadius(4),Padding=new Thickness(6,2,6,2),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,MaxWidth=Model.Columns[col].Width-16};
                }
                if(Model.Columns[col].Key=="Progress"&&ProgressValue is not null)
                {
                    var bar=new Border{Height=3,VerticalAlignment=VerticalAlignment.Bottom,Background=Color("#2496cf"),HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(2)};
                    var progress=new Grid{Height=23,VerticalAlignment=VerticalAlignment.Center};progress.Children.Add(bar);progress.Children.Add(text);text.HorizontalAlignment=HorizontalAlignment.Left;text.VerticalAlignment=VerticalAlignment.Top;text.FontSize=10.5;content=progress;
                    progress.SizeChanged+=(_,e)=>bar.Width=e.NewSize.Width*(progress.Tag is double value?value:0)/100;
                }
                cell=new Border{Child=content,Padding=new Thickness(10,0,6,0),BorderThickness=new Thickness(0,0,1,1),BorderBrush=PlanningUi.Brush("LimsBorderBrush")};
                Grid.SetColumn(cell,col);if(col<FrozenColumns){cell.RenderTransform=_frozenTranslation;Canvas.SetZIndex(cell,10);}
                cell.PointerPressed+=Pressed;grid.Children.Add(cell);
            }
            else
            {
                cell=(Border)grid.Children[col];text=CellText(cell);
            }
            text.Text=Model.Value(row,col);cell.Tag=new SheetCell(row,col);
            if(cell.Child is StackPanel job)
            {
                var detail=(TextBlock)job.Children[1];detail.Text=string.Join(" · ",new[]{Model.Rows[row].WorkflowLabel,Model.Rows[row].OnHold?"ON HOLD":null,Model.Rows[row].JobLabel}.Where(s=>!string.IsNullOrWhiteSpace(s)));
                detail.Visibility=detail.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            }
            // Text automation names identify actual cell coordinates for assistive technology and runtime acceptance.
            AutomationProperties.SetName(text,$"F{row+1} C{col+1} · {Model.Columns[col].Title} · {text.Text}");
            ToolTipService.SetToolTip(cell,Model.Columns[col].Key=="Job"?$"{text.Text}{(Model.Rows[row].OnHold?"\nON HOLD · "+Model.Rows[row].HoldReason:"")}{(Model.Rows[row].JobLabel is{} label?"\nEtiqueta: "+label:"")}":text.Text);
        }
        _realized[item]=grid;PaintGrid(grid,row);args.Handled=true;
    }
    private void Pressed(object sender,PointerRoutedEventArgs args)
    {
        var point=args.GetCurrentPoint(_rows);var cell=(SheetCell)((Border)sender).Tag;
        if(point.Properties.IsRightButtonPressed){EndDrag();if(SingleCellContextSelection||!Model.Contains(cell.Row,cell.Column)){Model.Select(cell.Row,cell.Column);Changed();}return;}
        if(!point.Properties.IsLeftButtonPressed)return;
        Model.Select(cell.Row,cell.Column,Shift());Changed();FocusTable(false);_pointer=new(args.GetCurrentPoint(_horizontal).Position.X,point.Position.Y);
        if(args.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Touch)return;
        _dragOrigin=_pointer;_dragging=true;_rows.CapturePointer(args.Pointer);
        if(!_frameListening){CompositionTarget.Rendering+=DragFrame;_frameListening=true;}args.Handled=true;
    }
    private void Moved(object sender,PointerRoutedEventArgs args)
    {if(!_dragging)return;if(!args.GetCurrentPoint(_rows).Properties.IsLeftButtonPressed){EndDrag();return;}_pointer=new(args.GetCurrentPoint(_horizontal).Position.X,args.GetCurrentPoint(_rows).Position.Y);if(Math.Abs(_pointer.X-_dragOrigin.X)<4&&Math.Abs(_pointer.Y-_dragOrigin.Y)<4)return;_autoScroll.Start();_pointerDirty=true;args.Handled=true;}
    private void DragFrame(object? sender,object args){if(_dragging&&_pointerDirty)ExtendPointer();}
    private void EndDrag(){_dragging=false;_pointerDirty=false;_autoScroll.Stop();if(_frameListening){CompositionTarget.Rendering-=DragFrame;_frameListening=false;}}
    private void VerticalChanged(object? sender,ScrollViewerViewChangedEventArgs args){if(_dragging)_pointerDirty=true;UpdateFocus();}
    private void ExtendPointer()
    {
        _pointerDirty=false;
        var cell=PlanningSheetGeometry.HitTest(Model.Columns,_pointer.X,_pointer.Y,_horizontal.HorizontalOffset,_vertical?.VerticalOffset??0,FrozenWidth,_rows.ActualHeight,_rowHeight);
        Model.Select(cell.Row,cell.Column,true);Changed();
    }
    private void AutoScroll()
    {
        if(!_dragging||Model.Rows.Count==0)return;
        if(_vertical is {} v){double delta=PlanningSheetGeometry.EdgeStep(_pointer.Y,_rows.ActualHeight);if(delta!=0){var next=Math.Clamp(v.VerticalOffset+delta,0,v.ScrollableHeight);if(next!=v.VerticalOffset){v.ChangeView(null,next,null,true);_pointerDirty=true;}}}
        // Selecting the pinned cells must not move the columns underneath them.
        double dx=_pointer.X>=0&&_pointer.X<FrozenWidth?0:PlanningSheetGeometry.EdgeStep(_pointer.X-FrozenWidth,_horizontal.ActualWidth-FrozenWidth);
        if(dx!=0){var next=Math.Clamp(_horizontal.HorizontalOffset+dx,0,_horizontal.ScrollableWidth);if(next!=_horizontal.HorizontalOffset){_horizontal.ChangeView(next,null,null,true);_pointerDirty=true;}}
    }
    private bool Shift()=>_shiftPressed||new[]{VirtualKey.Shift,VirtualKey.LeftShift,VirtualKey.RightShift}.Any(key=>(InputKeyboardSource.GetKeyStateForCurrentThread(key)&CoreVirtualKeyStates.Down)!=0);
    private async void Key(object sender,KeyRoutedEventArgs args)
    {
        if(args.OriginalSource is TextBox||RespectHandledEnter&&args.Key==VirtualKey.Enter&&args.Handled)return;
        if(args.Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift){_shiftPressed=true;return;}
        bool ctrl=(InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)&CoreVirtualKeyStates.Down)!=0;
        if(ctrl&&args.Key==VirtualKey.C){args.Handled=true;if(CopyRequested is{} copy)await copy();return;}
        if(ctrl&&args.Key==VirtualKey.V){args.Handled=true;if(PasteRequested is{} paste)await paste();return;}
        if(ctrl&&args.Key==VirtualKey.A){Model.SelectAll();Changed();args.Handled=true;return;}
        if(args.Key==VirtualKey.Escape){Model.Select(Model.Active.Row,Model.Active.Column);Changed();args.Handled=true;return;}
        if(ctrl&&args.Key==VirtualKey.Space){Model.SelectColumn(Model.Active.Column);Changed();args.Handled=true;return;}
        if(args.Key==VirtualKey.Enter){args.Handled=true;if(OpenRequested is{} open)await open();return;}
        if(args.Key==VirtualKey.F2){args.Handled=true;if(EditRequested is{} edit)await edit(Model.Active.Row,Model.Active.Column);return;}
        int dr=args.Key==VirtualKey.Down?1:args.Key==VirtualKey.Up?-1:0,dc=args.Key==VirtualKey.Right?1:args.Key==VirtualKey.Left?-1:0;
        if(dr!=0||dc!=0){Model.Select(Model.Active.Row+dr,Model.Active.Column+dc,Shift());Changed();EnsureVisible();args.Handled=true;}
    }
    public void FocusTable(bool ensureVisible=true)
    {
        if(!ensureVisible){_rows.Focus(FocusState.Programmatic);return;}
        if(_rows.ContainerFromIndex(Model.Active.Row) is ListViewItem row)row.Focus(FocusState.Programmatic);
        else _rows.Focus(FocusState.Programmatic);
        EnsureVisible();
        var active=Model.Active;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>
        {
            if(!_dragging&&Model.Active==active&&Model.Rows.Count>active.Row)EnsureVisible();
        });
    }
    public void Select(int row,int column){Model.Select(row,column);Changed();EnsureVisible();}
    public (double Horizontal,double Vertical) ScrollPosition=>(_horizontal.HorizontalOffset,_vertical?.VerticalOffset??0);
    public void RestoreScroll((double Horizontal,double Vertical) position){_rows.UpdateLayout();_horizontal.ChangeView(position.Horizontal,null,null,true);_vertical?.ChangeView(null,position.Vertical,null,true);}
    public void EnsureVisible()
    {
        if(Model.Rows.Count==0)return;
        if(_vertical is{} vertical)
        {var top=Model.Active.Row*_rowHeight;var bottom=top+_rowHeight;var offset=vertical.VerticalOffset;if(top<offset)offset=top;else if(bottom>offset+vertical.ViewportHeight)offset=bottom-vertical.ViewportHeight;if(Math.Abs(offset-vertical.VerticalOffset)>.25)vertical.ChangeView(null,Math.Clamp(offset,0,vertical.ScrollableHeight),null,true);}
        if(Model.Active.Column>=FrozenColumns)
        {
            double left=Model.Columns.Take(Model.Active.Column).Sum(c=>c.Width),right=left+Model.Columns[Model.Active.Column].Width;
            var offset=_horizontal.HorizontalOffset;if(left<offset+FrozenWidth)offset=left-FrozenWidth;else if(right>offset+_horizontal.ViewportWidth)offset=right-_horizontal.ViewportWidth;
            if(Math.Abs(offset-_horizontal.HorizontalOffset)>.25)_horizontal.ChangeView(Math.Max(0,offset),null,null,true);
        }
    }
    private void Changed(){if(_paintedRange==Model.Range&&_paintedActive==Model.Active)return;SelectionFrames++;foreach(var grid in _realized.Values)if(grid.Tag is int row&&row<Model.Rows.Count)PaintGrid(grid,row,true);_paintedRange=Model.Range;_paintedActive=Model.Active;UpdateFocus();SelectionChanged?.Invoke();}
    public void Paint(){foreach(var grid in _realized.Values)if(grid.Tag is int row&&row<Model.Rows.Count)PaintGrid(grid,row);_paintedRange=Model.Range;_paintedActive=Model.Active;UpdateFocus();}
    private void PaintGrid(Grid grid,int row,bool selectionOnly=false)
    {
        for(int col=0;col<grid.Children.Count;col++)
        {
            var cell=(Border)grid.Children[col];var text=CellText(cell);bool active=Model.Active==new SheetCell(row,col),selected=Model.Contains(row,col);
            if(selectionOnly&&selected==(row>=_paintedRange.Top&&row<=_paintedRange.Bottom&&col>=_paintedRange.Left&&col<=_paintedRange.Right))continue;
            SelectionCellWrites++;
            cell.Background=PlanningUi.Brush(active?"LimsSurfaceElevatedBrush":selected?"LimsSurfaceSecondaryBrush":row%2==0?"LimsSurfaceBrush":"LimsInputBackgroundBrush");
            if(selected)cell.Background=_selectionBackground;
            cell.BorderBrush=PlanningUi.Brush(selected?"LimsAccentBrush":"LimsBorderBrush");
            if(RowTone?.Invoke(row) is {} tone){if(!selected)cell.Background=Color(tone.Background);text.Foreground=Color(tone.Foreground);}
            if(selectionOnly)continue;
            text.Text=Model.Value(row,col);
            text.FontWeight=Model.Columns[col].Key is "Job" or "DigitizationState" or "Progress" or "Priority"?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
            text.Foreground=PlanningUi.Brush(Model.Columns[col].Key=="Job"?(Model.Rows[row].OnHold?"LimsWarningBrush":"LimsInformationBrush"):Model.Columns[col].Key=="DigitizationState"?(Model.Rows[row].Complete?"LimsSuccessBrush":Model.Rows[row].DigitizationState=="Información incompleta"?"LimsWarningBrush":"LimsTextSecondaryBrush"):"LimsTextPrimaryBrush");
            if(Model.Columns[col].Key=="State")text.Foreground=PlanningUi.Brush(Model.Value(row,col) switch{"Retenido"=>"LimsWarningBrush","Resuelto"=>"LimsSuccessBrush",_=>"LimsTextSecondaryBrush"});
            if(Model.Columns[col].Key=="JobState")text.Foreground=PlanningUi.Brush(Model.Rows[row].JobState=="No informado"?"LimsTextSecondaryBrush":"LimsInformationBrush");
            if(Model.Columns[col].Key is "Job" or "WorkflowLabel"&&Model.Rows[row].WorkflowKind is{} workflow)
                text.Foreground=Color(workflow switch{"Reanalysis"=>"#62B8FF","Revalidation"=>"#B49BFF","Reprocess"=>"#F0BF70","Subcontract"=>"#5ACDBA",_=>"#F1A182"});
            if(Model.Columns[col].Key=="Progress")text.Foreground=PlanningUi.Brush(Model.Rows[row].Progress=="REPORTADO"?"LimsSuccessBrush":Model.Rows[row].ProgressPercent is null?"LimsTextSecondaryBrush":"LimsInformationBrush");
            if(Model.Columns[col].Key=="Priority")text.Foreground=PlanningUi.Brush(Model.Rows[row].Priority=="VENCIDO"?"LimsWarningBrush":"LimsInformationBrush");
            if(RowTone?.Invoke(row) is {} rowTone)text.Foreground=Color(rowTone.Foreground);
            if(cell.Child is Grid progress&&ProgressValue is not null){var value=ProgressValue(row)??0;progress.Tag=value;var bar=(Border)progress.Children[0];bar.Width=progress.ActualWidth*value/100;bar.Background=Color(ProgressColor?.Invoke(row)??"#2496cf");}
            if(CellForegroundResource?.Invoke(row,Model.Columns[col].Key) is {} colorKey)text.Foreground=PlanningUi.Brush(colorKey);
            if(cell.Child is Border badge)badge.Background=Model.Columns[col].Key=="JobState"?UnknownBadge:Model.Rows[row].Complete?DigitizedBadge:Model.Rows[row].DigitizationState=="Información incompleta"?PendingBadge:UnknownBadge;

        }
    }
    private static TextBlock CellText(Border cell)=>cell.Child is TextBlock value?value:cell.Child is Grid progress?(TextBlock)progress.Children[1]:cell.Child is StackPanel job?(TextBlock)job.Children[0]:(TextBlock)((Border)cell.Child).Child;
    private static readonly SolidColorBrush DigitizedBadge=Color("#16392E"),PendingBadge=Color("#44331B"),UnknownBadge=Color("#193345");
    private static SolidColorBrush SelectionBackground()
    {
        var background=((SolidColorBrush)PlanningUi.Brush("LimsSurfaceBrush")).Color;
        var selection=((SolidColorBrush)PlanningUi.Brush("LimsSelectionBrush")).Color;
        byte Blend(byte value,byte basis)=>(byte)((value*selection.A+basis*(255-selection.A))/255);
        return new(Windows.UI.Color.FromArgb(255,Blend(selection.R,background.R),Blend(selection.G,background.G),Blend(selection.B,background.B)));
    }
    private void PinJob()
    {
        _frozenTranslation.X=_horizontal.HorizontalOffset;UpdateFocus();
    }
    private void UpdateFocus()
    {
        if(Model.Rows.Count==0||Model.Columns.Count==0||_rows.ActualHeight<=0){_focusCell.Visibility=Visibility.Collapsed;return;}
        var origin=_rows.TransformToVisual(this).TransformPoint(new());var cell=Model.Active;
        var left=Model.Columns.Take(cell.Column).Sum(c=>c.Width)+origin.X+(cell.Column<FrozenColumns?_horizontal.HorizontalOffset:0);
        var top=origin.Y+cell.Row*_rowHeight-(_vertical?.VerticalOffset??0);
        _focusClip.Rect=new(0,origin.Y,ActualWidth,Math.Max(0,_rows.ActualHeight));
        _focusCell.Width=Model.Columns[cell.Column].Width;_focusCell.Height=_rowHeight;Canvas.SetLeft(_focusCell,left);Canvas.SetTop(_focusCell,top);
        _focusCell.Visibility=cell.Column>=FrozenColumns&&left<FrozenWidth-.5?Visibility.Collapsed:Visibility.Visible;
    }
}
