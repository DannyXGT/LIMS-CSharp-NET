using System.Text.Json;
using Lims.Contracts.Planning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Lims.Desktop.Planning;

internal static class PlanningWorkflowDialog
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static async Task<bool> Show(PlanningApiClient api,XamlRoot root,string kind,PlanningWorkflowSelection selection)
    {
        var preview=await api.PreviewWorkflow(selection,CancellationToken.None);
        if(!preview.IsSuccess||preview.Value is not{} data)
        {
            await new ContentDialog{XamlRoot=root,Title="No se pudo preparar la gestión",Content=PlanningUi.Text(preview.Error??"Actualice Consulta y vuelva a seleccionar las pruebas."),CloseButtonText="Cerrar"}.ShowAsync();return false;
        }
        var repeats=PlanningWorkflowKinds.Repeats(kind);var label=PlanningWorkflowKinds.Label(kind);
        var reason=PlanningUi.Field("Motivo obligatorio",max:1000);reason.AcceptsReturn=true;reason.Height=70;
        var destination=PlanningUi.Field("Laboratorio / proveedor de subcontrato",max:200);destination.Visibility=kind=="Subcontract"?Visibility.Visible:Visibility.Collapsed;
        var count=PlanningUi.Text("",13);var error=new InfoBar{Severity=InfoBarSeverity.Error,IsOpen=false,IsClosable=false};
        var list=new StackPanel{Spacing=4};var checks=new List<(PlanningWorkflowTarget Target,CheckBox Check)>();
        var message=repeats?"Se creará una ejecución nueva para cada prueba marcada, sin copiar su digitación. La original conservará resultados e historial. "+(kind=="Reanalysis"?"El nuevo trabajo se mostrará como RE + JOB.":"La nueva ejecución se identificará como "+label+" y necesitará su propio check de Report List."):
            "Solo las pruebas marcadas saldrán de programación. Se conservarán sus datos e historial y podrán retomarse desde Gestiones de pruebas.";
        var content=PlanningUi.Stack(PlanningUi.Text(message,13,true),count,new ScrollViewer{Content=list,MaxHeight=220,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},destination,reason,error);content.Spacing=10;content.MaxWidth=620;
        var dialog=new ContentDialog{XamlRoot=root,Title=label+" · elegir pruebas",Content=content,PrimaryButtonText="Registrar "+label.ToLowerInvariant(),CloseButtonText="Cancelar",DefaultButton=ContentDialogButton.Primary};
        var all=new CheckBox{Content="Seleccionar todas las pruebas disponibles",IsThreeState=true};
        foreach(var target in data.Items)
        {
            var eligible=target.ActiveKind is null&&(!repeats||!target.NoProgram&&target.Classified&&!target.RepeatInProgress&&!string.IsNullOrWhiteSpace(target.Laboratory));
            var hint=target.ActiveKind is not null?"Ya gestionada; revise la bandeja":repeats&&target.RepeatInProgress?"Finalice la repetición actual antes de repetir otra vez":!eligible?"Requiere equivalencia y laboratorio programables":target.Complete?"Original digitada":"Original sin digitación completa";
            var caption=PlanningUi.Stack(PlanningUi.Text(target.Job+" · "+target.Test,13),PlanningUi.Text(target.OriginalTest+" · "+target.Laboratory+" · Ingreso: "+(target.InDate?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)??"No informado")+" · "+hint,11,true));caption.Spacing=2;
            ToolTipService.SetToolTip(caption,"Ejecución: "+target.ExecutionId);
            var check=new CheckBox{Content=caption,IsEnabled=eligible,IsChecked=eligible,HorizontalAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(check,target.Job+" · "+target.OriginalTest+" · "+target.ExecutionId.ToString()[..8]);
            list.Children.Add(check);checks.Add((target,check));check.Click+=(_,_)=>Update();
        }
        all.Click+=(_,_)=>{var select=!checks.Where(p=>p.Check.IsEnabled).All(p=>p.Check.IsChecked==true);foreach(var pair in checks.Where(p=>p.Check.IsEnabled))pair.Check.IsChecked=select;Update();};list.Children.Insert(0,all);
        void Update()
        {
            var selected=checks.Count(p=>p.Check.IsChecked==true);var available=checks.Count(p=>p.Check.IsEnabled);var jobs=data.Items.Select(t=>t.Job).Distinct(StringComparer.Ordinal).Count();
            all.IsEnabled=available>0;all.IsChecked=selected==0?false:selected==available?true:null;
            count.Text=$"{selected} de {data.Items.Count} pruebas seleccionadas · {jobs} {(jobs==1?"JOB":"JOBs")}";
            dialog.IsPrimaryButtonEnabled=selected>0&&!string.IsNullOrWhiteSpace(reason.Text)&&(kind!="Subcontract"||!string.IsNullOrWhiteSpace(destination.Text));
        }
        reason.TextChanged+=(_,_)=>Update();destination.TextChanged+=(_,_)=>Update();Update();
        string? retryKey=null;var requestId=Guid.Empty;bool saved=false,saving=false;
        dialog.Closing+=(_,args)=>{if(saving)args.Cancel=true;};
        dialog.PrimaryButtonClick+=async(_,args)=>
        {
            var deferral=args.GetDeferral();args.Cancel=true;saving=true;dialog.IsPrimaryButtonEnabled=false;dialog.CloseButtonText="Guardando…";content.IsHitTestVisible=false;
            try
            {
                var targets=checks.Where(p=>p.Check.IsChecked==true).Select(p=>p.Target).ToArray();
                var key=JsonSerializer.Serialize(new{kind,targets,Reason=reason.Text,Destination=destination.Text},Json);
                if(key!=retryKey){retryKey=key;requestId=Guid.NewGuid();}
                var response=await api.CreateWorkflow(new(requestId,kind,targets,data.Revision,reason.Text,destination.Text),CancellationToken.None);
                if(response.IsSuccess){saved=true;args.Cancel=false;}else{error.Message=response.Error??"No se confirmó el guardado. Conserve la selección y reintente.";error.IsOpen=true;}
            }
            finally{saving=false;content.IsHitTestVisible=true;dialog.CloseButtonText="Cancelar";Update();deferral.Complete();}
        };
        await dialog.ShowAsync();return saved;
    }
}
