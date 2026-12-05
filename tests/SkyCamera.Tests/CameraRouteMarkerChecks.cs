using InfiniteEnergy.Camera;

internal static class CameraRouteMarkerChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const long context=123,player=456;
        var target=new CameraRouteTarget("CandleSpace",1,2,30);
        byte[] bytes=CameraRouteMarker.Encode(target,2,7,context,player,789,1000,1100,1200,15,1000000,1000000,1300);
        byte[] Read(long at,int n)=>bytes.AsSpan((int)at,n).ToArray();
        CameraFocusMarker ReadMarker(long now=1000000)=>CameraRouteMarker.Read(Read,0,context,player,now);
        void I(int at,int value)=>BitConverter.GetBytes(value).CopyTo(bytes,at);
        void Q(int at,long value)=>BitConverter.GetBytes(value).CopyTo(bytes,at);
        check(CameraRouteProtocol.Offset+CameraRouteProtocol.Bytes<=CameraRouteMarker.Offset
            &&CameraRouteMarker.Offset+CameraRouteMarker.Bytes*CameraRouteMarker.Slots<=4096,"both route marker snapshots are disjoint from the route table and stay inside the allocated data page");
        check(ReadMarker()==new CameraFocusMarker(1,2,30,7,789),"route target decodes as immutable world geometry without a focus command");
        I(8,3);check(ReadMarker()==null,"partially published route target cannot be consumed");I(8,2);
        I(12,0);check(ReadMarker()==null,"disabled route marker cannot be consumed");I(12,1);
        Q(24,player+1);check(ReadMarker()==null,"route marker rejects another account publication");Q(24,player);
        check(ReadMarker(999999)==null&&ReadMarker(2500001)==null&&ReadMarker(2499999)!=null,"route marker requires a recent monotonic heartbeat");
        I(72,BitConverter.SingleToInt32Bits(float.NaN));check(ReadMarker()==null,"route marker rejects nonfinite coordinates");I(72,BitConverter.SingleToInt32Bits(1));
        int reads=0;
        var torn=CameraRouteMarker.Read((at,n)=>{var result=Read(at,n);if(++reads==1)I(8,4);return result;},0,context,player,1000000);
        check(torn==null,"route marker rejects a snapshot replaced during the read");
    }
}
