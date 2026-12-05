using System.Text.Json;
using InfiniteEnergy.Camera;

internal static class CurveFixtures
{
    internal static CameraToneCurve LegacyIdentity => CameraToneCurve.FromPoints(Enumerable.Range(0,9).Select(i=>new CameraCurvePoint(i*125,i*125)).ToArray());
    internal static CameraToneCurve Dense => CameraToneCurve.FromPoints(Enumerable.Range(0,32).Select(i=>new CameraCurvePoint(i*1000/31,i==31?1000:i%2==0?200:800)).ToArray());
    internal static void CheckDynamic(Action<bool,string> check, Func<CameraProfessional,CameraPhotoQuality,byte[]> build)
    {
        var identity=CameraToneCurve.Identity;
        var curve=identity.Insert(333,600,out int index);
        check(index==1 && curve.Count==3 && identity.Count==2,"arbitrary curve insertion leaves the source immutable");
        check(curve.Insert(333,200,out int same)==curve && same==1,"same input coordinate selects existing knot without duplicates");
        check(curve.Move(1,420,700).Remove(1)==identity,"moving and deleting an inserted point restores the two endpoint curve");
        var copy=curve.Points;copy[1]=new(10,10);
        var equal=CameraToneCurve.FromPoints(curve.Points);
        check(curve.Points[1]==new CameraCurvePoint(333,600) && equal==curve && equal.GetHashCode()==curve.GetHashCode()
            && new HashSet<CameraToneCurve>{curve,equal}.Count==1,"curve arrays are owned and value equality reuses shader cache entries");
        foreach(var c in new[]{identity,curve,Dense})
        {
            check(JsonSerializer.Deserialize<CameraToneCurve>(JsonSerializer.Serialize(c))==c,"variable curve JSON round trip: "+c.Count);
            var shader=build(CameraProfessional.Default with{Enabled=true,RedCurve=c},null);
            check(c.IsIdentity ? shader.SequenceEqual(build(CameraProfessional.Default with{Enabled=true},null))
                : c.Points.All(p=>Math.Abs(CameraFilterChecks.Grade(shader,new[]{p.X/1000f,.2f,.3f,.7f},new[]{.5f,.5f})[0]-p.Y/1000f)<.00005f),"generated shader matches every variable knot: "+c.Count);
        }
        string[] names={"Black","DeepShadows","Shadows","LowMidtones","Midtones","HighMidtones","Lights","HighLights","White"};
        var legacy=LegacyIdentity.Move(3,366,410).Move(6,770,800);
        string oldJson=JsonSerializer.Serialize(names.Select((name,i)=>(name,point:legacy.Points[i])).ToDictionary(p=>p.name,p=>p.point));
        check(JsonSerializer.Deserialize<CameraToneCurve>(oldJson)==legacy,"old nine named knots load with exact coordinates and interpolation");
        foreach(var operation in new Action[]{()=>identity.Remove(0),()=>curve.Remove(2),()=>Dense.Insert(1,20,out _),()=>CameraToneCurve.FromPoints(new[]{new CameraCurvePoint(0,0)})})
        {bool rejected=false;try{operation();}catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){rejected=true;}check(rejected,"curve endpoints and bounded point budget reject invalid edits");}
        bool malformed=false;try{JsonSerializer.Deserialize<CameraToneCurve>("{\"Points\":[{\"X\":0,\"Y\":0},{\"X\":0,\"Y\":1000}]}");}catch(JsonException){malformed=true;}
        check(malformed,"malformed saved curve is rejected before camera application");
    }
}
