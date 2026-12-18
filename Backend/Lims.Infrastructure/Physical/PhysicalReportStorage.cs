using System.Security.Cryptography;
using System.Text;
using Lims.Application.Planning;

namespace Lims.Infrastructure.Physical;

public sealed partial class PhysicalStore
{
    private static (string Pdf,string Xlsx) ReportPaths(string job,string method,Guid form,Guid report,int revision)
    {
        var directory=Path.Combine(ReportFolder(job,48),ReportFolder(method,64));
        var name=$"Hoja-{form:N}_Rev-{revision:D2}_{report:N}";
        return(Path.Combine(directory,name+".pdf"),Path.Combine(directory,name+".xlsx"));
    }
    private static string ReportFolder(string value,int maximum)
    {
        if(string.IsNullOrWhiteSpace(value))throw new PlanningValidationException("El reporte necesita JOB y método para organizar sus archivos.");
        var original=value.Trim();
        var name=new string(original.Select(ch=>char.IsControl(ch)||"<>:\"/\\|?*".Contains(ch)?'_':ch).ToArray()).TrimEnd(' ','.');
        var device=name.Split('.')[0].TrimEnd(' ');
        if(name.Length==0||name is "." or ".."||device.Equals("CON",StringComparison.OrdinalIgnoreCase)||device.Equals("PRN",StringComparison.OrdinalIgnoreCase)||device.Equals("AUX",StringComparison.OrdinalIgnoreCase)||device.Equals("NUL",StringComparison.OrdinalIgnoreCase)||
            device.Length==4&&(device.StartsWith("COM",StringComparison.OrdinalIgnoreCase)||device.StartsWith("LPT",StringComparison.OrdinalIgnoreCase))&&device[3] is >= '1' and <= '9')name="_"+name;
        if(name.Length>maximum||!name.Equals(original,StringComparison.Ordinal))
        {
            var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(original)))[..10];
            name=name[..Math.Min(name.Length,maximum-11)]+"_"+hash;
        }
        return name;
    }
}
