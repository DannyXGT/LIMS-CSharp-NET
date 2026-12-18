using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Lims.Contracts.Authentication;
using Lims.Contracts.Physical;
using Lims.Desktop.Physical;
using Lims.Desktop.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Lims.Desktop.VisualHarness;

public partial class App
{
    private ContentControl? _physicalOverlay;private PhysicalProgrammingView? _physicalView;private Window? _physicalChild;private bool _physicalNavigationAdded;
    private Func<JsonElement,Task>? _physicalInspect;
    private async Task ShowPhysicalAsync(JsonElement data)
    {
        _physicalChild?.Close();_physicalChild=null;_physicalView?.Dispose();
        var scenario=data.TryGetProperty("scenario",out var value)?value.GetString()??"general":"general";
        if(scenario.StartsWith("print-",StringComparison.Ordinal)&&scenario!="print-empty"){await ShowPhysicalPrintAsync(scenario);return;}
        var http=new PhysicalFixtureHttp(scenario);var reader=new PhysicalFixtureReader();
        var printTransport=scenario.StartsWith("worksheet-",StringComparison.Ordinal)?new PhysicalFixturePrintTransport(http,scenario=="worksheet-failure"):null;
        IReadOnlyList<string> permissions=scenario=="cut-scan"?[PhysicalPermissions.View,PhysicalPermissions.Cut]:scenario=="read-only"?[PhysicalPermissions.View]:PhysicalPermissions.All;
        var profile=new UserProfile(1,"Técnico de Corte · sintético","synthetic.invalid",scenario=="cut-scan"?"Técnico de Corte":"Administrador",null,permissions);
        var view=new PhysicalProgrammingView(new PlanningApiClient(http),()=>permissions,()=>profile,reader,printTransport);_physicalView=view;
        var host=new Grid{RequestedTheme=ElementTheme.Dark,Background=PlanningUi.Brush("LimsBackgroundBrush")};host.Children.Add(view);
        var overlay=new ContentControl{Content=host,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};Grid.SetRow(overlay,1);
        var workspace=(Grid)_shell!.FindName("Workspace");if(_physicalOverlay is not null)workspace.Children.Remove(_physicalOverlay);workspace.Children.Add(overlay);_physicalOverlay=overlay;_shell.SelectWorkspace("planning");_shell.SetPlanningWorkspaceAccess(true);
        if(!_physicalNavigationAdded){_shell.AddPlanningNavigationItem("Programación Física","planning-section");_physicalNavigationAdded=true;}
        if(_window!.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)presenter.Restore();
        _window.AppWindow.MoveAndResize(new RectInt32(0,0,data.TryGetProperty("width",out var width)?width.GetInt32():1366,data.TryGetProperty("height",out var height)?height.GetInt32():768));
        await Task.Delay(100);await view.Load();
        var tab=scenario switch{"cut" or "cut-scan" or "identify-parts" or "toast-expiry" or "cut-menu" or "menu-scan-pause" or "reader-menu" or "reader-reconnect" or "reader-status" or "reader-paused" or "reader-invalid" or "reader-keyboard"=>"Cut","laundry"=>"Laundry","prepare" or "prepare-scan" or "paper-deliver" or "prepare-window-reopen" or "form-preview-reopen"=>"Prepare","verify" or "verify-open" or "parts-editor" or "paper-verify" or "window-reopen" or "window-run-reopen" or "window-dirty-reopen"=>"Verify",_=>"General"};
        if(tab!="General")await (Task)typeof(PhysicalProgrammingView).GetMethod("SelectTab",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[tab])!;
        if(scenario.StartsWith("prepare-quantity",StringComparison.Ordinal))await (Task)typeof(PhysicalProgrammingView).GetMethod("SelectTab",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,["Prepare"])!;
        var beforeQueries=http.PageQueries;var beforePrepare=http.Counts()["Prepare"];
        if(scenario=="form-batch-preview")
        {
            var bytes=await File.ReadAllBytesAsync(data.GetProperty("pdf").GetString()!);
            var preview=new PhysicalFormPrintWindow(new[]{bytes,bytes,bytes},"Validación local · tres hojas",false);
            typeof(PhysicalProgrammingView).GetMethod("Track",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[preview]);
            var pagesField=typeof(PhysicalFormPrintWindow).GetField("_pages",BindingFlags.Instance|BindingFlags.NonPublic)!;
            for(var i=0;i<160&&((System.Collections.ICollection)pagesField.GetValue(preview)!).Count!=3;i++)await Task.Delay(25);
            if(((System.Collections.ICollection)pagesField.GetValue(preview)!).Count!=3)throw new InvalidOperationException("Batch preview did not render all three PDFs.");
            await CaptureImportWindow(preview,"physical-form-batch-preview-child.png");
            File.WriteAllText(Path.Combine(_directory,"physical-form-batch-preview-workflow.json"),JsonSerializer.Serialize(new{Passed=true,Pages=3,Boundary="Three real PDF pages rendered in WinUI. Native print dialog disabled for this fixture; no physical output."}));
        }
        if(scenario=="cut")
        {
            var stationAction=(Button)Field("_stationAction");var menu=(MenuFlyoutItem)Field("_openStation");
            if(stationAction.Visibility!=Visibility.Collapsed||menu.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Cut exposes preparation actions.");
            await (Task)typeof(PhysicalProgrammingView).GetMethod("OpenSelected",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null)!;
            if(((List<Window>)Field("_windows")).Count!=0)throw new InvalidOperationException("Cut opened an editor instead of remaining ready to scan.");
        }
        if(scenario.StartsWith("prepare-quantity",StringComparison.Ordinal))
        {
            var target=http.Rows.First(r=>r.Test=="CROCKING"&&PhysicalWipPresentation.Contains(r,"Prepare")&&r.States["Prepare"]!="Done");
            reader.Emit(PhysicalBarcode.Sticker(http.Rows.IndexOf(target)+1));var windows=(List<Window>)Field("_windows");
            for(var i=0;i<80&&windows.Count==0;i++)await Task.Delay(25);
            var preparation=windows.OfType<PhysicalPreparationWindow>().Single();
            object PrepField(string name)=>typeof(PhysicalPreparationWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(preparation)!;
            for(var i=0;i<80&&!(bool)PrepField("_loaded");i++)await Task.Delay(25);
            if(!(bool)PrepField("_loaded"))throw new InvalidOperationException("Preparation did not load.");
            ((ComboBox)PrepField("_format")).SelectedIndex=0;var quantity=(NumberBox)PrepField("_quantity");quantity.Value=2.5;
            var generate=(Button)PrepField("_generate");if(generate.IsEnabled)throw new InvalidOperationException("A fractional sheet count was accepted.");
            quantity.Value=3;if(!generate.IsEnabled)throw new InvalidOperationException("Quantity alone with the chosen format should allow preparation without cut identification.");
            var create=typeof(PhysicalPreparationWindow).GetMethod("CreateAndPrint",BindingFlags.Instance|BindingFlags.NonPublic)!;
            async Task ClickGenerate()
            {
                var countBefore=http.FormRequests.Count;
                var peer=new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(generate);
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                for(var i=0;i<120&&(http.FormRequests.Count==countBefore||(bool)PrepField("_busy"));i++)await Task.Delay(25);
                await Task.Delay(50);
                if(http.FormRequests.Count!=countBefore+1)throw new InvalidOperationException("The real generate button did not submit exactly one request.");
            }
            await ClickGenerate();
            if(scenario=="prepare-quantity-timeout")
            {
                if(PrepField("_pendingRequest") is not PhysicalFormRequest)throw new InvalidOperationException("A response lost after save discarded its request identity.");
                if(!generate.IsEnabled)throw new InvalidOperationException("The real generate button disabled its pending retry.");
                await ClickGenerate();
                if(http.FormRequests.Count!=2||http.FormRequests[0]!=http.FormRequests[1])throw new InvalidOperationException("Retry changed the form request.");
            }
            if(http.CreatedForms.Count!=3||http.CreatedForms.Select(f=>f.Id).Distinct().Count()!=3||target.States["Prepare"]=="Done")throw new InvalidOperationException("Quantity did not generate three separate pending sheets.");
            var count=http.FormRequests.Count;await (Task)create.Invoke(preparation,null)!;if(http.FormRequests.Count!=count)throw new InvalidOperationException("The same preparation was duplicated.");
            await CaptureImportWindow(preparation,"physical-"+scenario+"-window.png");
            File.WriteAllText(Path.Combine(_directory,"physical-"+scenario+"-quantity.json"),JsonSerializer.Serialize(new{Passed=true,Quantity=3,Forms=http.CreatedForms.Select(f=>f.Id),Requests=http.FormRequests.Select(r=>r.RequestId),Boundary="Real WinUI preparation; synthetic HTTP. Deliberate print-file failure; no printer invoked."}));
        }
        if(scenario=="search-auto")
        {
            var search=(TextBox)Field("_search");search.Text="SYNTHETIC000";search.Text="SYNTHETIC00042";
            for(var i=0;i<60&&http.PageQueries==beforeQueries;i++)await Task.Delay(25);
            await Task.Delay(100);
            if(http.PageQueries!=beforeQueries+1||((List<PhysicalRow>)Field("_rows")).Count!=1)throw new InvalidOperationException("Debounced search did not query the entire source exactly once.");
        }
        if(scenario.StartsWith("worksheet-",StringComparison.Ordinal))
        {
            reader.Emit("GUAT26000001");
            for(var i=0;i<120&&printTransport!.Calls==0;i++)await Task.Delay(25);
            await Task.Delay(150);
            if(http.ScanCalls!=1||printTransport!.Calls!=1||printTransport.LastItems.Count!=2||printTransport.LastItems.Any(p=>p.Job!="GUAT26000001"))throw new InvalidOperationException("Worksheet did not automatically generate and send exactly its two stickers.");
            if(http.Rows.Take(2).Any(r=>r.States["Cut"]=="Done"))throw new InvalidOperationException("Printing a worksheet incorrectly marked cutting.");
            var child=((List<Window>)Field("_windows")).OfType<PhysicalWorksheetWindow>().Single();await CaptureImportWindow(child,"physical-"+scenario+"-progress.png");
            if(scenario=="worksheet-failure")
            {
                if(http.PrintActions.Last().Action!="Failed"||!((TextBlock)typeof(PhysicalWorksheetWindow).GetField("_message",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(child)!).Text.Contains("No se pudo imprimir",StringComparison.Ordinal))throw new InvalidOperationException("Failed print was not shown and persisted.");
            }
            else
            {
                if(http.PrintActions.Count!=2||http.PrintActions[0].Action!="Reserved"||http.PrintActions[1].Action!="Submitted")throw new InvalidOperationException("The automatic print did not reserve then persist submission.");
                for(var i=0;i<120&&((List<Window>)Field("_windows")).Count>0;i++)await Task.Delay(25);
                if(((List<Window>)Field("_windows")).Count!=0||(string)Field("_activeTab")!="Cut")throw new InvalidOperationException("Automatic printing did not return to cutting.");
                if(scenario=="worksheet-duplicate")
                {
                    reader.Emit("GUAT26000001");await Task.Delay(500);
                    if(printTransport.Calls!=1||http.PrintActions.Count!=2||http.GeneratedStickers!=2)throw new InvalidOperationException("Rescanning the worksheet duplicated printing or identity.");
                }
                else
                {
                    reader.Emit(PhysicalBarcode.Sticker(1));for(var i=0;i<80&&http.ScanCalls<2;i++)await Task.Delay(25);
                    if(http.Rows[0].States["Cut"]!="Done"||http.Rows[1].States["Cut"]=="Done")throw new InvalidOperationException("The sticker did not mark exactly its corresponding test as cut.");
                }
            }
            File.WriteAllText(Path.Combine(_directory,"physical-"+scenario+"-workflow.json"),JsonSerializer.Serialize(new{Passed=true,AutomaticGeneration=true,AutomaticPrintStart=true,printTransport.Calls,Stickers=printTransport.LastItems.Select(i=>i.Test),http.GeneratedStickers,Actions=http.PrintActions,Cut=http.Rows[0].States["Cut"],Boundary="Real WinUI scanner and workflow; synthetic HTTP and injected print transport. No physical printer output."}));
        }
        if(scenario=="unconfigured")
        {
            await (Task)typeof(PhysicalProgrammingView).GetMethod("SelectTab",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,["Unconfigured"])!;
            if(((List<PhysicalRow>)Field("_rows")).Count!=1)throw new InvalidOperationException("A missing route was hidden.");
            await (Task)typeof(PhysicalProgrammingView).GetMethod("OpenSelected",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null)!;
            var child=((List<Window>)Field("_windows")).OfType<PhysicalRouteWindow>().Single();await Task.Delay(300);await CaptureImportWindow(child,"physical-configure-route.png");
        }
        if(scenario=="reader-general")
        {
            reader.Emit(PhysicalBarcode.Sticker(1));await Task.Delay(100);
            if(http.ScanCalls!=0||(int)Field("_receivedScans")!=1||!((TextBlock)Field("_receipt")).Text.Contains("General es de consulta",StringComparison.Ordinal))throw new InvalidOperationException("General silently discarded a received scan.");
        }
        if(scenario=="reader-paused")
        {
            typeof(PhysicalProgrammingView).GetField("_scannerPaused",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(view,true);
            reader.Emit(PhysicalBarcode.Sticker(1));await Task.Delay(100);
            if(http.ScanCalls!=0||!((TextBlock)Field("_receipt")).Text.Contains("F8",StringComparison.Ordinal))throw new InvalidOperationException("Paused scanner silently discarded a read.");
        }
        if(scenario=="reader-invalid")
        {
            reader.Emit("PH1ZZ");await Task.Delay(100);
            if(http.ScanCalls!=0||(int)Field("_receivedScans")!=1||!((TextBlock)Field("_receipt")).Text.Contains("Código no válido",StringComparison.Ordinal))throw new InvalidOperationException("Invalid barcode was not explained.");
        }
        if(scenario=="reader-status")
        {
            const string error="Puerto ocupado · COM4 · cierre otra aplicación que use el lector";
            reader.Report(new(false,"COM4",error));await Task.Delay(100);
            if(((TextBlock)Field("_reader")).Text!=error||((TextBlock)Field("_readerSummary")).Text!="Puerto ocupado")throw new InvalidOperationException("The real port error was hidden.");
            reader.Report(new(true,"COM4","Conectado"));await Task.Delay(100);
            if((int)Field("_receivedScans")!=0||!((TextBlock)Field("_readerSummary")).Text.Contains("Puerto abierto",StringComparison.Ordinal))throw new InvalidOperationException("Port opening was mistaken for a received barcode.");
        }
        if(scenario=="reader-reconnect")
        {
            var connections=reader.ConnectCalls;
            typeof(PhysicalProgrammingView).GetField("_readerPort",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(view,"COM4");
            typeof(PhysicalProgrammingView).GetField("_readerBaud",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(view,19200);
            typeof(PhysicalProgrammingView).GetMethod("RestartReader",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null);
            if(reader.ConnectCalls!=connections+1||reader.LastPort!="COM4"||reader.LastBaud!=19200)throw new InvalidOperationException("Reconnect did not apply the selected connection.");
        }
        if(scenario=="reader-keyboard")
        {
            var search=(TextBox)Field("_search");var buffer=(ReportScannerInput)Field("_keyboard");
            var flush=typeof(PhysicalProgrammingView).GetMethod("FlushKeyboard",BindingFlags.Instance|BindingFlags.NonPublic)!;
            search.Focus(FocusState.Programmatic);search.Text="LACOSTE"+PhysicalBarcode.Sticker(1);buffer.Append(PhysicalBarcode.Sticker(1));
            if(!(bool)flush.Invoke(view,null)!)throw new InvalidOperationException("Physical keyboard frame was ignored.");
            for(var i=0;i<60&&http.ScanCalls==0;i++)await Task.Delay(30);
            if(http.ScanCalls!=1||search.Text!="LACOSTE")throw new InvalidOperationException("Keyboard frame changed the manual search.");
            buffer.Append("PH1ZZ");if(!(bool)flush.Invoke(view,null)!)throw new InvalidOperationException("Invalid PH frame was silently ignored.");
            buffer.Append("LACOSTE");if((bool)flush.Invoke(view,null)!)throw new InvalidOperationException("Ordinary typing was mistaken for a scan.");
            typeof(PhysicalProgrammingView).GetMethod("BeginAction",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,["Stickers"]);
            buffer.Append("GUAT26025770");if(!(bool)flush.Invoke(view,null)!)throw new InvalidOperationException("Worksheet frame was ignored in sticker generation mode.");
        }
        if(scenario=="cut-scan")
        {
            reader.Emit(PhysicalBarcode.Sticker(1));reader.Emit(PhysicalBarcode.Sticker(2));
            for(var i=0;i<60&&http.ScanCalls<2;i++)await Task.Delay(50);
            await Task.Delay(100);reader.Emit(PhysicalBarcode.Sticker(1));
            for(var i=0;i<60&&http.ScanCalls<3;i++)await Task.Delay(50);
            await Task.Delay(100);
            if(http.PageQueries!=beforeQueries||http.ScanCalls!=3||http.Counts()["Prepare"]!=beforePrepare+2||http.Rows[0].Stamps!["Cut"].ActorName!=profile.Name)throw new InvalidOperationException("Inline continuous scanning, actor or counters mismatch.");
        }
        if(scenario=="table-only")await (Task)typeof(PhysicalProgrammingView).GetMethod("ToggleTableOnly",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null)!;
        if(scenario=="print-empty")
        {
            var print=new PhysicalPrintWindow(new PlanningApiClient(http));typeof(PhysicalProgrammingView).GetMethod("Track",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[print]);await Task.Delay(600);await CaptureImportWindow(print,"physical-print-empty.png");
        }
        if(scenario=="identify-parts"){await (Task)typeof(PhysicalProgrammingView).GetMethod("OpenSelected",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null)!;if(((List<Window>)Field("_windows")).Count!=0)throw new InvalidOperationException("Cut still opens identification.");}
        if(scenario=="toast-expiry"){reader.Emit(PhysicalBarcode.Sticker(1));reader.Emit(PhysicalBarcode.Sticker(2));for(var i=0;i<60&&http.ScanCalls<2;i++)await Task.Delay(30);await Task.Delay(100);var bubbles=(StackPanel)Field("_notifications");if(bubbles.Children.Count!=2)throw new InvalidOperationException("Expected one independent bubble per read.");await Task.Delay(500);await CaptureImportWindow(_window,"physical-toast-bubbles.png");await Task.Delay(5400);if(bubbles.Children.Count!=0)throw new InvalidOperationException("Scan bubbles did not expire.");}
        if(scenario is "verify-open" or "prepare-scan" or "parts-editor" or "paper-deliver" or "paper-verify")
        {
            var target=http.Rows.First(r=>PhysicalWipPresentation.Contains(r,tab)&&r.States[tab]!="Done");reader.Emit(scenario.StartsWith("paper-",StringComparison.Ordinal)?PhysicalBarcode.Form(target.ExecutionId):PhysicalBarcode.Sticker(http.Rows.IndexOf(target)+1));
            for(var i=0;i<60&&http.ScanCalls==0;i++)await Task.Delay(50);
            if(scenario is not ("prepare-scan" or "paper-deliver"))
            {
                var windows=(List<Window>)Field("_windows");for(var i=0;i<60&&windows.Count==0;i++)await Task.Delay(50);
                var editor=windows.OfType<PhysicalWorkWindow>().Single();PhysicalForm? selected=null;
                for(var i=0;i<80&&selected is null;i++){await Task.Delay(50);if(scenario=="parts-editor"){var list=(ListView)typeof(PhysicalWorkWindow).GetField("_forms",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editor)!;if(list.Items.Count>0&&list.SelectedIndex<0)list.SelectedIndex=0;}selected=(PhysicalForm?)typeof(PhysicalWorkWindow).GetField("_selected",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editor);}
                if(selected is null||selected.RunId!=target.RunId||!selected.Prepared||http.Rows.Single(r=>r.ExecutionId==target.ExecutionId).States["Verify"]=="Done")throw new InvalidOperationException("Verification did not open the prepared assay or completed prematurely.");
                var scansBefore=http.ScanCalls;reader.Emit(PhysicalBarcode.Sticker(1));await Task.Delay(100);if(http.ScanCalls!=scansBefore)throw new InvalidOperationException("A background scan was registered while the assay editor was open.");
                var witnessValues=(Dictionary<string,Func<string>>)typeof(PhysicalWorkWindow).GetField("_values",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editor)!;
                if(!witnessValues.ContainsKey("referenceMaterial"))throw new InvalidOperationException("Verification lost the witness reference field.");
                if(typeof(PhysicalWorkWindow).GetField("_add",BindingFlags.Instance|BindingFlags.NonPublic) is not null)throw new InvalidOperationException("Verification still owns the form generator.");
                await Task.Delay(400);await CaptureImportWindow(editor,"physical-verify-editor.png");
            }
            else if(scenario=="prepare-scan")
            {
                var windows=(List<Window>)Field("_windows");for(var i=0;i<60&&windows.Count==0;i++)await Task.Delay(50);
                var selection=windows.OfType<PhysicalPreparationWindow>().Single();await Task.Delay(500);
                if(http.Rows.Single(r=>r.ExecutionId==target.ExecutionId).States["Prepare"]=="Done")throw new InvalidOperationException("Sticker incorrectly completed the essay.");
                var part=(ComboBox)typeof(PhysicalPreparationWindow).GetField("_part",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(selection)!;part.SelectedIndex=0;await Task.Delay(100);
                await CaptureImportWindow(selection,"physical-paper-format-selection.png");
            }
            else if(http.Rows.Single(r=>r.ExecutionId==target.ExecutionId).States["Prepare"]!="Done")throw new InvalidOperationException("Paper delivery did not confirm.");
            if(http.PrintCalls!=0)throw new InvalidOperationException("An ordinary station scan caused printing.");
        }
        if(scenario is "window-run-reopen" or "window-dirty-reopen")
        {
            var table=(PlanningSheetGrid)Field("_sheet");table.Select(0,0);
            await (Task)typeof(PhysicalProgrammingView).GetMethod("OpenSelected",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,null)!;
            var windows=(List<Window>)Field("_windows");var editor=windows.OfType<PhysicalWorkWindow>().Single();
            object EditorField(string name)=>typeof(PhysicalWorkWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editor)!;
            var forms=(ListView)EditorField("_forms");
            for(var i=0;i<80&&forms.Items.Count!=3;i++)await Task.Delay(25);
            if(forms.Items.Count!=3)throw new InvalidOperationException("Expected three separate forms in the assay window.");
            forms.SelectedIndex=0;await Task.Delay(100);
            var items=(IReadOnlyList<PhysicalForm>)EditorField("_items");var row=((List<PhysicalRow>)Field("_rows"))[0];
            var open=typeof(PhysicalProgrammingView).GetMethod("OpenWork",BindingFlags.Instance|BindingFlags.NonPublic)!;
            open.Invoke(view,[row,false,items[1].Id]);await Task.Delay(100);
            if(((PhysicalForm)EditorField("_selected")).Id!=items[1].Id)throw new InvalidOperationException("Reopening did not select the requested existing form.");
            var oldRun=row.RunId;var next=row with{RunId=Guid.NewGuid(),Version=row.Version+1};
            if(scenario=="window-dirty-reopen")
            {
                var grade=VisualDescendants<ComboBox>((StackPanel)EditorField("_editor")).First();grade.SelectedItem="4";
                if(!(bool)EditorField("_dirty"))throw new InvalidOperationException("Editing a real result did not mark the form dirty.");
                var values=(Dictionary<string,Func<string>>)EditorField("_values");var before=values.ToDictionary(v=>v.Key,v=>v.Value());
                open.Invoke(view,[row,false,items[2].Id]);await Task.Delay(100);
                http.Rows[http.Rows.FindIndex(r=>r.ExecutionId==row.ExecutionId)]=next;
                open.Invoke(view,[next,false,next.RunId]);await Task.Delay(100);
                if(windows.Count!=1||!ReferenceEquals(windows[0],editor)||((PhysicalForm)EditorField("_selected")).Id!=items[1].Id||
                    (Guid)EditorField("_viewRun")!=oldRun||before.Any(pair=>values[pair.Key]()!=pair.Value)||!(bool)EditorField("_dirty"))
                    throw new InvalidOperationException("Reopening overwrote unsaved results or duplicated their window.");
            }
            else
            {
                http.Rows[http.Rows.FindIndex(r=>r.ExecutionId==row.ExecutionId)]=next;
                open.Invoke(view,[next,false,next.RunId]);
                for(var i=0;i<80&&((PhysicalForm?)typeof(PhysicalWorkWindow).GetField("_selected",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(editor))?.RunId!=next.RunId;i++)await Task.Delay(25);
                var selected=(PhysicalForm)EditorField("_selected");
                if(windows.Count!=1||!ReferenceEquals(windows[0],editor)||selected.RunId!=next.RunId||selected.Id!=next.RunId)
                    throw new InvalidOperationException("A new physical run duplicated its assay window or selected the wrong form.");
            }
            await CaptureImportWindow(editor,"physical-"+scenario+"-child.png");
            File.WriteAllText(Path.Combine(_directory,"physical-"+scenario+"-workflow.json"),JsonSerializer.Serialize(new{Passed=true,SingleWindow=true,RequestedFormSelected=true,DirtyInputPreserved=scenario=="window-dirty-reopen",RepeatedRunReused=scenario=="window-run-reopen",Boundary="Real WinUI editor, actual grade selection and reopen paths; synthetic HTTP/run changes. No results saved to a server."}));
        }
        if(scenario=="form-preview-reopen")
        {
            ((PlanningSheetGrid)Field("_sheet")).Select(0,0);
            typeof(PhysicalProgrammingView).GetMethod("OpenPreparation",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[((List<PhysicalRow>)Field("_rows"))[0]]);
            var preparation=((List<Window>)Field("_windows")).OfType<PhysicalPreparationWindow>().Single();
            var formsField=typeof(PhysicalPreparationWindow).GetField("_forms",BindingFlags.Instance|BindingFlags.NonPublic)!;
            for(var i=0;i<80&&((IReadOnlyList<PhysicalForm>)formsField.GetValue(preparation)!).Count==0;i++)await Task.Delay(25);
            var form=((IReadOnlyList<PhysicalForm>)formsField.GetValue(preparation)!)[0];
            var created=0;Window Create(){created++;return new Window{Content=new TextBlock{Text="Vista de impresión sintética · sin impresora"}};}
            var preview=PlanningUi.ShowWindow("physical:form-print:"+form.Id,Create);
            try
            {
                var print=typeof(PhysicalPreparationWindow).GetMethod("Reprint",BindingFlags.Instance|BindingFlags.NonPublic)!;
                for(var i=0;i<5;i++)await (Task)print.Invoke(preparation,[form])!;
                if(http.PrintCalls!=0||created!=1||!ReferenceEquals(preview,PlanningUi.ShowWindow("physical:form-print:"+form.Id,Create)))
                    throw new InvalidOperationException("Reopening a form preview repeated its print request or created another window.");
                if(!((TextBlock)typeof(PhysicalPreparationWindow).GetField("_message",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(preparation)!).Text.Contains("ya está abierta",StringComparison.Ordinal))
                    throw new InvalidOperationException("Reopening an existing preview incorrectly required a reason for another print.");
                File.WriteAllText(Path.Combine(_directory,"physical-form-preview-reopen-workflow.json"),JsonSerializer.Serialize(new{Passed=true,SinglePreview=true,NoAdditionalPrintRequest=true,Boundary="Real preparation reopen path with an already registered synthetic preview. No PDF rendering or printer operation."}));
            }
            finally{preview.Close();}
        }
        if(scenario is "window-reopen" or "prepare-window-reopen")
        {
            var open=typeof(PhysicalProgrammingView).GetMethod("OpenSelected",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var table=(PlanningSheetGrid)Field("_sheet");table.Select(0,0);
            if(scenario=="prepare-window-reopen")typeof(PhysicalProgrammingView).GetMethod("OpenPreparation",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[((List<PhysicalRow>)Field("_rows"))[0]]);
            else await (Task)open.Invoke(view,null)!;await Task.Delay(250);
            var windows=(List<Window>)Field("_windows");var first=windows.Single();
            ((Microsoft.UI.Windowing.OverlappedPresenter)first.AppWindow.Presenter).Minimize();
            for(var i=0;i<5;i++){if(scenario=="prepare-window-reopen")typeof(PhysicalProgrammingView).GetMethod("OpenPreparation",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(view,[((List<PhysicalRow>)Field("_rows"))[0]]);else await (Task)open.Invoke(view,null)!;}
            if(windows.Count!=1||!ReferenceEquals(first,windows[0])||((Microsoft.UI.Windowing.OverlappedPresenter)first.AppWindow.Presenter).State==Microsoft.UI.Windowing.OverlappedPresenterState.Minimized)
                throw new InvalidOperationException("Reopening a physical job duplicated its window or left it minimized.");
            await CaptureImportWindow(first,"physical-"+scenario+"-child.png");
        }
        var sheet=(PlanningSheetGrid)Field("_sheet");view.UpdateLayout();
        if(sheet.Model.Columns.Sum(c=>c.Width)>sheet.ActualWidth+.5)throw new InvalidOperationException("Physical columns overflow their viewport.");
        if(scenario is "actions-menu" or "cut-menu" or "menu-scan-pause")
        {
            var menu=(MenuFlyout)Field("_actions");menu.ShowAt((Button)Field("_actionButton"));await Task.Delay(350);
            if((int)Field("_popupCount")!=1)throw new InvalidOperationException("Actions flyout was not tracked.");
            await CapturePhysicalPopup(view.XamlRoot,"physical-"+scenario+"-popup.png");
            if(scenario=="menu-scan-pause")
            {
                reader.Emit(PhysicalBarcode.Sticker(1));await Task.Delay(100);if(http.ScanCalls!=0)throw new InvalidOperationException("Reader captured input while actions were open.");
                if(((Queue<PhysicalScan>)Field("_queue")).Count!=1||(int)Field("_receivedScans")!=1)throw new InvalidOperationException("The menu silently discarded a received barcode.");
                menu.Hide();for(var i=0;i<60&&http.ScanCalls==0;i++)await Task.Delay(30);
                if(http.ScanCalls!=1)throw new InvalidOperationException("Queued read did not resume after closing actions.");
            }
        }
        if(scenario is "filters-menu" or "reader-menu")
        {
            ((Flyout)Field(scenario=="filters-menu"?"_filterFlyout":"_readerFlyout")).ShowAt((Button)Field("_actionButton"));await Task.Delay(350);
            var popup=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(view.XamlRoot).Single(p=>p.IsOpen);
            if(popup.Child is not Control control||control.RequestedTheme!=ElementTheme.Dark)throw new InvalidOperationException("The physical flyout did not use the dark theme.");
        }
        if(scenario is not ("empty" or "error")){for(var i=0;i<40&&sheet.RealizedRows==0;i++)await Task.Delay(50);if(sheet.RealizedRows==0)throw new InvalidOperationException("Native physical rows were not realized.");}
        await Task.Delay(500);await CaptureImportWindow(_window,"physical-"+scenario+".png");
        var rows=(List<PhysicalRow>)Field("_rows");var actualCounts=(Dictionary<string,int>?)Field("_counts");var canCapture=(bool)typeof(PhysicalProgrammingView).GetProperty("CanCapture",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(view)!;
        if(typeof(PhysicalProgrammingView).GetField("_scanInput",BindingFlags.Instance|BindingFlags.NonPublic) is not null)throw new InvalidOperationException("A manual scanner field remains in the view.");
        if(actualCounts is not null&&actualCounts["General"]!=http.Rows.Count&&scenario!="empty")throw new InvalidOperationException("Counts were limited to the current page.");
        if(scenario=="cut-scan"&&(rows[0].States["Cut"]!="Done"||PhysicalWipPresentation.Tone(rows[0],"Cut").Background!="#1b4937"))throw new InvalidOperationException("Completed cutting row was lost or not green.");
        File.WriteAllText(Path.Combine(_directory,"physical-"+scenario+"-acceptance.json"),JsonSerializer.Serialize(new{Passed=true,Scenario=scenario,Tab=(string)Field("_activeTab"),Rows=rows.Count,Counts=actualCounts,ScannerEnabled=canCapture,ManualScannerField=false,ScanCalls=http.ScanCalls,PageQueries=http.PageQueries,NoTableReloadAfterScan=scenario!="cut-scan"||beforeQueries==http.PageQueries,StageStamp=rows.FirstOrDefault()?.Stamps?.GetValueOrDefault("Cut"),sheet.RealizedRows,TableHeight=sheet.ActualHeight,NoHorizontalOverflow=sheet.Model.Columns.Sum(c=>c.Width)<=sheet.ActualWidth+.5,host.XamlRoot.RasterizationScale,Boundary="Real WinUI view and scanner interface; synthetic HTTP and identity. Persistence separately verified in disposable PostgreSQL."}));
        _physicalInspect=async command=>
        {
            if(command.TryGetProperty("expectedScans",out var scans)&&http.ScanCalls!=scans.GetInt32())throw new InvalidOperationException($"Expected {scans.GetInt32()} scans, received {http.ScanCalls}.");
            var search=(TextBox)Field("_search");if(command.TryGetProperty("expectedSearch",out var expectedSearch)&&search.Text!=expectedSearch.GetString())throw new InvalidOperationException("Keyboard scanning changed the manual search.");
            await CaptureImportWindow(_window,"physical-keyboard.png");
            File.WriteAllText(Path.Combine(_directory,"physical-keyboard-state.json"),JsonSerializer.Serialize(new{Passed=true,ManualScannerField=false,http.ScanCalls,http.PageQueries,Search=search.Text,Receipt=((TextBlock)Field("_receipt")).Text,Rows=http.Rows.Take(2),Counts=http.Counts(),Boundary="Real keyboard events in WinUI; synthetic HTTP and identity."}));
        };
        object Field(string name)=>typeof(PhysicalProgrammingView).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(view)!;
    }
    private async Task CapturePhysicalPopup(XamlRoot root,string filename)
    {
        var popup=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Single(p=>p.IsOpen);
        if(popup.Child is not Control control||control.RequestedTheme!=ElementTheme.Dark)throw new InvalidOperationException("The physical popup did not use the dark presentation theme.");
        var image=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();await image.RenderAsync(control);
        var buffer=await image.GetPixelsAsync();var pixels=new byte[buffer.Length];using(var reader=Windows.Storage.Streams.DataReader.FromBuffer(buffer))reader.ReadBytes(pixels);
        var folder=await Windows.Storage.StorageFolder.GetFolderFromPathAsync(_directory);var file=await folder.CreateFileAsync(filename,Windows.Storage.CreationCollisionOption.ReplaceExisting);
        using var stream=await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        var encoder=await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,(uint)image.PixelWidth,(uint)image.PixelHeight,96,96,pixels);await encoder.FlushAsync();
    }
    private sealed class PhysicalFixturePrintTransport(PhysicalFixtureHttp http,bool fail):IPhysicalPrintTransport
    {
        public int Calls{get;private set;}public List<PhysicalPrintRequest> LastItems{get;private set;}=[];
        public Task PrintAsync(IReadOnlyList<PhysicalPrintRequest> items,PhysicalPrintLayout layout,bool calibration)
        {
            Calls++;LastItems=items.ToList();if(http.PrintActions.LastOrDefault()?.Action!="Reserved")throw new InvalidOperationException("Print transport was invoked before its server reservation.");
            if(fail)throw new InvalidOperationException("Fallo sintético de impresora para validar recuperación");return Task.CompletedTask;
        }
    }
    private sealed class PhysicalFixtureReader:IReportScanner
    {
        public event Action<ReportScannerState>? Status;public event Action<string>? Received;
        public int ConnectCalls{get;private set;}public string? LastPort{get;private set;}public int LastBaud{get;private set;}
        public void Connect(string? path=null,int baud=9600){ConnectCalls++;LastPort=path;LastBaud=baud;Status?.Invoke(new(false,null,"COM no detectado"));}
        public void Report(ReportScannerState state)=>Status?.Invoke(state);
        public void Emit(string code){Status?.Invoke(new(true,"COM sintético","Conectado"));Received?.Invoke(code);}public void Disconnect(){ }public void Dispose(){ }
    }
    private sealed class PhysicalFixtureHttp:HttpMessageHandler,IHttpClientFactory
    {
        private readonly string _scenario;private readonly List<PhysicalTemplate> _templates;private readonly Dictionary<Guid,PhysicalSpecimenSet> _parts=[];
        public int PageQueries{get;private set;}public int ScanCalls{get;private set;}public int PrintCalls{get;private set;}
        public List<PhysicalRow> Rows{get;}=[];
        public int GeneratedStickers{get;private set;}
        public List<PhysicalPrintAction> PrintActions{get;}=[];
        private readonly List<(Guid Run,PhysicalPrintRequest Request)> _prints=[];
        public List<PhysicalFormRequest> FormRequests{get;}=[];public List<PhysicalForm> CreatedForms{get;}=[];
        public PhysicalFixtureHttp(string scenario)
        {
            _scenario=scenario;using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"PhysicalTemplates","physical.crocking.json")));
            _templates=JsonSerializer.Deserialize<List<PhysicalTemplate>>(json.RootElement.GetProperty("Physical").GetProperty("Templates").GetRawText(),JsonSerializerOptions.Web)!;
            for(var i=1;i<=2500;i++)
            {
                string[] route=i%5==0?["Cut","Laundry","Prepare","Verify"]:["Cut","Prepare","Verify"];
                var states=PhysicalStations.All.ToDictionary(s=>s,s=>route.Contains(s,StringComparer.Ordinal)?"Pending":"NA",StringComparer.Ordinal);
                if(i%3==0)states["Cut"]="Done";if(i%30==0)states["Laundry"]="Done";
                if(i%9==0&&(states["Laundry"] is "NA" or "Done"))states["Prepare"]="Done";
                var stamps=new Dictionary<string,PhysicalStageStamp>();foreach(var stage in route.Where(s=>states[s]=="Done"))stamps.Add(stage,new(2,"Operador anterior · sintético",DateTimeOffset.UtcNow.AddHours(-2),"Diurno"));
                Rows.Add(new(Guid.NewGuid(),Guid.NewGuid(),$"SYNTHETIC{i:D5}",i%5==0?"ENSAYO CON LAVADO":"CROCKING","Buyer sintético","Vendor sintético","Regular",new(2026,12,9),new(2026,12,10),i%17==0?"NA":i%19==0?"Sin Muestra":null,true,false,"10:30",i%7==0?"VENCIDO":"Regular",Guid.NewGuid(),1,0,states,$"Cliente sintético {i%6+1}",route,stamps));
            }
            if(scenario.StartsWith("worksheet-",StringComparison.Ordinal)||scenario=="unconfigured")
            {
                Rows[0]=Rows[0] with{Job="GUAT26000001",RunId=null};
                Rows[1]=Rows[1] with{Job="GUAT26000001",EpisodeId=Rows[0].EpisodeId,RunId=null,Test="ENSAYO SIN RUTA",Route=[],States=PhysicalStations.All.ToDictionary(s=>s,_=>"Unconfigured")};
            }
        }
        public Dictionary<string,int> Counts()=>_scenario=="empty"?PhysicalStations.All.Prepend("General").ToDictionary(s=>s,_=>0,StringComparer.Ordinal):new(StringComparer.Ordinal){["General"]=Rows.Count,["Unconfigured"]=Rows.Count(r=>PhysicalWipPresentation.Contains(r,"Unconfigured")),["Cut"]=_scenario=="missing-schema"?0:Rows.Count(r=>PhysicalWipPresentation.Contains(r,"Cut")),["Laundry"]=_scenario=="missing-schema"?0:Rows.Count(r=>PhysicalWipPresentation.Contains(r,"Laundry")),["Prepare"]=_scenario=="missing-schema"?0:Rows.Count(r=>PhysicalWipPresentation.Contains(r,"Prepare")),["Verify"]=_scenario=="missing-schema"?0:Rows.Count(r=>PhysicalWipPresentation.Contains(r,"Verify"))};
        public HttpClient CreateClient(string name)=>new(this,false){BaseAddress=new Uri("https://synthetic.invalid")};
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var path=request.RequestUri!.AbsolutePath;object result;if(path.Contains("/print",StringComparison.Ordinal))PrintCalls++;
            if(path.EndsWith("programming",StringComparison.Ordinal))
            {
                PageQueries++;if(_scenario=="error")return Error("No se pudo conectar con el servicio de planificación.",HttpStatusCode.ServiceUnavailable);
                var args=request.RequestUri.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split('=',2)).ToDictionary(p=>p[0],p=>Uri.UnescapeDataString(p.Length>1?p[1]:""));
                var tab=args.GetValueOrDefault("Tab")??"General";var page=int.TryParse(args.GetValueOrDefault("Page"),out var number)?number:1;
                var filtered=Rows.Where(r=>PhysicalWipPresentation.Contains(r,tab)).Where(r=>!args.TryGetValue("ExecutionId",out var execution)||r.ExecutionId.ToString()==execution).Where(r=>string.Join(' ',r.Job,r.Test,r.Customer).Contains(args.GetValueOrDefault("Search")??"",StringComparison.OrdinalIgnoreCase)).ToList();if(_scenario=="empty")filtered.Clear();
                var rows=filtered.Skip((page-1)*500).Take(500).ToList();if(_scenario=="missing-schema")rows=rows.Select(r=>r with{RunId=null,Route=[],Stamps=null,States=PhysicalStations.All.ToDictionary(s=>s,_=>"Unavailable")}).ToList();
                result=new PhysicalPage(rows,filtered.Count,page,500,new(_scenario!="missing-schema",true,_scenario=="missing-schema"?["physical_runs"]:[],"Puede consultar la planificación. El seguimiento de etapas aún debe habilitarse en el servidor."),Counts());
            }
            else if(path.EndsWith("/prints",StringComparison.Ordinal))
            {
                if(request.Method==HttpMethod.Get)
                {
                    var runs=request.RequestUri.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(v=>Guid.Parse(v.Split('=')[1])).ToHashSet();
                    result=_prints.Where(p=>runs.Contains(p.Run)).Select(p=>p.Request).ToArray();
                }
                else
                {
                    var action=(await request.Content!.ReadFromJsonAsync<PhysicalPrintAction>(cancellationToken))!;PrintActions.Add(action);
                    foreach(var id in action.PrintIds){var index=_prints.FindIndex(p=>p.Request.Id==id);var item=_prints[index];_prints[index]=(item.Run,item.Request with{State=action.Action});}
                    result=true;
                }
            }
            else if(path.EndsWith("worksheet",StringComparison.Ordinal))result=new PhysicalPage(Rows.Where(r=>r.Job=="GUAT26000001").ToArray(),Rows.Count(r=>r.Job=="GUAT26000001"),1,500,new(true,false,[]),Counts());
            else if(path.EndsWith("scan",StringComparison.Ordinal))
            {
                ScanCalls++;var scan=await request.Content!.ReadFromJsonAsync<PhysicalScan>(cancellationToken);var id=PhysicalBarcode.StickerId(scan!.Code);var formId=PhysicalBarcode.FormId(scan.Code);if(formId is {} formIdentity)id=Rows.FindIndex(r=>r.ExecutionId==formIdentity)+1;
                if(scan.Mode=="Stickers")
                {
                    var stickers=new List<PhysicalSticker>();
                    for(var i=0;i<2;i++)if(Rows[i].RunId is null)
                    {
                        var run=Guid.NewGuid();Rows[i]=Rows[i] with{RunId=run};var sticker=new PhysicalSticker(i+1,run,Rows[i].Job,Rows[i].Test,PhysicalBarcode.Sticker(i+1),DateTimeOffset.UtcNow);stickers.Add(sticker);
                        _prints.Add((run,new PhysicalPrintRequest(Guid.NewGuid(),sticker.Id,sticker.Job,sticker.Test,sticker.Barcode,sticker.CreatedAt,"Queued",null,null)));GeneratedStickers++;
                    }
                    return new(HttpStatusCode.OK){Content=JsonContent.Create(new PhysicalScanResult(stickers.Count>0?"Success":"Duplicate","Identificaciones verificadas",null,stickers))};
                }
                if(id is null||id<1||id>Rows.Count)return Error("Sticker físico desconocido.");var index=(int)id-1;var row=Rows[index];
                if(!PhysicalWipPresentation.Contains(row,scan.Mode))return Error("Complete las estaciones anteriores antes de continuar.");
                if(scan.Mode is "Verify" or "Forms"||scan.Mode=="Prepare"&&formId is null)result=new PhysicalScanResult("Open","Seleccione el formato.",row,[],Counts(),formId);
                else
                {
                    var duplicate=row.States[scan.Mode]=="Done";
                    if(!duplicate){var states=row.States.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);states[scan.Mode]="Done";var stamps=row.Stamps!.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);stamps[scan.Mode]=new(1,"Técnico de Corte · sintético",DateTimeOffset.UtcNow,scan.Shift);Rows[index]=row=row with{States=states,Stamps=stamps,Version=row.Version+1};}
                    result=new PhysicalScanResult(duplicate?"Duplicate":"Success",duplicate?"Ya estaba realizado.":"Operación confirmada por el servidor.",row,[],Counts());
                }
            }
            else if(path.EndsWith("templates",StringComparison.Ordinal))result=_templates;
            else if(_scenario.StartsWith("prepare-quantity",StringComparison.Ordinal)&&path.EndsWith("/forms",StringComparison.Ordinal)&&request.Method==HttpMethod.Post)
            {
                var create=(await request.Content!.ReadFromJsonAsync<PhysicalFormRequest>(cancellationToken))!;FormRequests.Add(create);
                if(CreatedForms.Count==0){var template=_templates.Single(t=>t.Id==create.TemplateId);for(var i=0;i<create.Quantity;i++)CreatedForms.Add(new(Guid.NewGuid(),create.RunId,create.Family,create.Method,template.Id,template.Revision,template.Sha256,create.Component,"Draft",0,false,new Dictionary<string,string>(),"Pending",null));}
                if(_scenario=="prepare-quantity-timeout"&&FormRequests.Count==1)throw new HttpRequestException("Synthetic response lost after commit.");
                result=CreatedForms;
            }
            else if(_scenario.StartsWith("prepare-quantity",StringComparison.Ordinal)&&path.EndsWith("/forms",StringComparison.Ordinal))result=CreatedForms;
            else if(_scenario.StartsWith("prepare-quantity",StringComparison.Ordinal)&&path.EndsWith("/specimens",StringComparison.Ordinal)){var row=Rows.Single(r=>path.Contains(r.RunId!.Value.ToString(),StringComparison.Ordinal));result=new PhysicalSpecimenSet(row.RunId!.Value,row.Version,[]);}
            else if(_scenario.StartsWith("prepare-quantity",StringComparison.Ordinal)&&path.EndsWith("/print",StringComparison.Ordinal))return Error("Fallo de impresión sintético. Recupere las mismas hojas.");
            else if(path.EndsWith("/specimens",StringComparison.Ordinal)){var row=Rows.Single(r=>path.Contains(r.RunId!.Value.ToString(),StringComparison.Ordinal));if(!_parts.TryGetValue(row.RunId!.Value,out var parts)){parts=new(row.RunId.Value,row.Version,[new(row.ExecutionId,"A","Fabric","Azul",_scenario!="identify-parts"),new(Guid.NewGuid(),"B","Fabric","Roja",_scenario!="identify-parts"),new(row.RunId.Value,"A","Print","Logotipo",_scenario!="identify-parts")]);_parts.Add(row.RunId.Value,parts);}result=parts;}
            else if(path.EndsWith("/runs",StringComparison.Ordinal)){var row=Rows.Single(r=>path.Contains(r.ExecutionId.ToString(),StringComparison.Ordinal));result=new[]{new PhysicalRunSummary(row.RunId!.Value,1,row.Version,row.States,DateTimeOffset.UtcNow)};}
            else if(path.EndsWith("/forms",StringComparison.Ordinal)){var row=Rows.Single(r=>path.Contains(r.RunId!.Value.ToString(),StringComparison.Ordinal));var template=_templates[0];var parts=_parts[row.RunId!.Value];result=parts.Items.Take(_scenario is "parts-editor" or "window-run-reopen" or "window-dirty-reopen"?3:1).Select(p=>new PhysicalForm(p.Id,row.RunId.Value,template.Family,template.Method,template.Id,template.Revision,template.Sha256,p.Label,"Draft",1,row.States["Prepare"]=="Done",new Dictionary<string,string>(),"Pending",null,p.Id)).ToArray();}
            else if(path.EndsWith("/stickers",StringComparison.Ordinal))result=Array.Empty<PhysicalSticker>();
            else result=Array.Empty<PhysicalReport>();
            return new(HttpStatusCode.OK){Content=JsonContent.Create(result)};
        }
        private static HttpResponseMessage Error(string detail,HttpStatusCode status=HttpStatusCode.BadRequest)=>new(status){Content=JsonContent.Create(new{detail})};
    }
}
