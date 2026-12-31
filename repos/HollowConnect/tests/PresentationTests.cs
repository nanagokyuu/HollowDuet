using System;
using System.Linq;
using Hkmp.Game.Client.Entity.Component;
using Hkmp.Game.Server;
using Hkmp.Networking.Packet;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;

internal static class PresentationTests {
    private static void Check(bool value,string message="presentation invariant failed"){if(!value)throw new Exception(message);}
    private static PresentationState State() {
        var state=new PresentationState{Revision=7};
        var root=new PresentationState.Node{Path="",Active=true};
        root.Sprites.Add(new PresentationState.Sprite{Frame=5,Clip="Roll",Playback=12,Enabled=true,Playing=true,Time=.25f,Fps=24,Color=new(1,1,1,1)});
        var leaf=new PresentationState.Node{Path="Roll%20Effect#0",OwnPose=true,Parent="e:7",Active=false,Position=new(1,2,3)};
        leaf.Renderers.Add(new PresentationState.Renderer{Enabled=false,Colors=2,Material=new(.1f,.2f,.3f,1)});leaf.Particles.Add(0);
        state.Nodes.Add(root);state.Nodes.Add(leaf);return state;
    }
    private static void Rejected(PresentationState s) {
        try{PresentationState.Decode(s.Encode());}catch(FormatException){return;}throw new Exception("malformed state accepted");
    }
    internal static void Register(Action<string,Action> test) {
        test("presentation complete root and decorative leaf roundtrip",()=>{
            var s=PresentationState.Decode(State().Encode());Check(s.Revision==7&&s.Nodes.Count==2);
            var root=s.Nodes[0].Sprites.Single();Check(root.Playback==12&&root.Clip=="Roll"&&root.Playing&&root.Time==.25f);
            var leaf=s.Nodes[1];Check(leaf.OwnPose&&!leaf.Active&&leaf.Position.Y==2&&!leaf.Renderers[0].Enabled&&leaf.Particles[0]==0);
        });
        test("presentation advancing animation does not dirty semantic state",()=>{
            var s=State();var p=new Packet();s.WriteBody(p,false);s.Nodes[0].Sprites[0].Time=30;s.Nodes[0].Sprites[0].Frame=200;
            var q=new Packet();s.WriteBody(q,false);Check(p.ContentEquals(q));Check(s.SamePresentation(PresentationState.Decode(State().Encode())));
            s.Nodes[0].Sprites[0].Playback++;q.Clear();s.WriteBody(q,false);Check(!p.ContentEquals(q),"same clip new activation was lost");Check(!s.SamePresentation(State()));
        });
        test("presentation stop and terminal frame remain recoverable",()=>{
            var s=State();s.Nodes[0].Sprites[0].Playing=false;s.Nodes[0].Sprites[0].Frame=71;
            var p=new Packet();s.WriteBody(p,false);s.Nodes[0].Sprites[0].Frame=72;var q=new Packet();s.WriteBody(q,false);Check(!p.ContentEquals(q));
            var r=PresentationState.Decode(s.Encode()).Nodes[0].Sprites[0];Check(!r.Playing&&r.Frame==72);
        });
        test("presentation snapshot needs no previously received delta",()=>{
            var lost=State();lost.Nodes[1].Active=true;var current=State();current.Revision=90;current.Nodes[1].Active=false;
            var restored=PresentationState.Decode(current.Encode());Check(!restored.Nodes[1].Active&&restored.Nodes[0].Sprites[0].Clip=="Roll");
        });
        test("presentation order rejects late retry duplicate and survives epoch change",()=>{
            var s=new PresentationOrder();Check(s.Accept(2,100));Check(!s.Accept(2,99)&&!s.Accept(2,100));Check(s.Accept(2,101));Check(s.Accept(3,1));
            s.Clear();Check(s.Accept(3,1));Check(s.Accept(4,uint.MaxValue)&&s.Accept(4,0)&&!s.Accept(4,uint.MaxValue));
            var cache=new ServerEntityData();Check(cache.PresentationOrder.Accept(1,12)&&!cache.PresentationOrder.Accept(1,11));
        });
        test("presentation takeover revision advances beyond server and client history",()=>{
            const uint epoch=9;var server=new PresentationOrder();var client=new PresentationOrder();uint highest=0;
            for(uint r=1;r<=50;r++){highest=r;Check(server.Accept(epoch,r)&&client.Accept(epoch,r));}
            Check(server.Accept(epoch,51),"server should retain an in-flight revision the takeover host has not received");
            var takeoverRevision=PresentationComponent.AdvanceRevisionForTakeover(0,highest,true);
            Check(takeoverRevision==114,"takeover should reserve 64 revisions of in-flight headroom");
            var first=unchecked(takeoverRevision+1);
            Check(server.Accept(epoch,first)&&client.Accept(epoch,first),"takeover revision was rejected");
            Check(!server.Accept(epoch,50)&&!client.Accept(epoch,50),"old host retry overwrote takeover history");
            var fresh=new PresentationOrder();Check(PresentationComponent.AdvanceRevisionForTakeover(0,0,false)==0&&fresh.Accept(epoch,1),"fresh host must start at revision one");
            Check(PresentationComponent.AdvanceRevisionForTakeover(200,highest,true)==264,"takeover must preserve a newer local revision");
        });
        test("presentation aggregate budget bounds many entities and an oversized state",()=>{
            var budget=new PresentationBudget();var sent=0;
            for(var frame=0;frame<200;frame++)for(var entity=0;entity<80;entity++)if(budget.Spend(frame*.01f,300))sent+=300;
            Check(sent<=PresentationBudget.Burst+PresentationBudget.BytesPerSecond*2);
            budget=new PresentationBudget();Check(budget.Spend(0,16000));Check(!budget.Spend(.01f,100));Check(budget.Spend(.5f,100));Check(!budget.Spend(1,PresentationState.MaxBytes+1));
        });
        test("presentation periodic heartbeats preserve burst headroom for new hazard transitions",()=>{
            var budget=new PresentationBudget();
            // Periodic heartbeats can use the upper half of Burst but must stop before exhausting the reserve.
            var periodicSent=0;
            while(budget.Spend(0,500,periodic:true))periodicSent++;
            Check(periodicSent>0&&periodicSent<10,"periodic heartbeats should stop at the reserve floor");
            Check(!budget.Spend(0,500,periodic:true),"periodic heartbeat must not consume reserved headroom");
            // Immediate/initial transitions can still spend from the reserved headroom.
            var urgentSent=0;
            while(budget.Spend(0,500,periodic:false))urgentSent++;
            Check(urgentSent>=6,"initial hazard snapshots must still fit in reserved burst");
            // Oversized periodic snapshots (> Burst - PeriodicReserve) still pass once the bucket refills to Burst.
            var largeBudget=new PresentationBudget();
            Check(largeBudget.Spend(0,5000,periodic:true),"oversized periodic heartbeat should pass on a full bucket");
            Check(!largeBudget.Spend(0,5000,periodic:true),"back-to-back oversized periodic heartbeat must wait");
        });
        test("combat vector and collider readers recover stream alignment on invalid numbers",()=>{
            foreach(var bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,100001f,-100001f}) {
                for(var slot=0;slot<3;slot++) {
                    var p=new Packet();
                    for(var i=0;i<3;i++)p.Write(i==slot?bad:(float)(i+1));
                    p.Write(4f);p.Write(5f);p.Write(6f);
                    var r=new Packet(p.ToArray());
                    Check(!CombatStateComponent.TryReadVector(r,out _),"bad vector accepted");
                    Check(CombatStateComponent.TryReadVector(r,out var next)&&next.x==4f&&next.y==5f&&next.z==6f,"stream misaligned after bad vector");
                }
                for(var slot=0;slot<2;slot++) {
                    var p=new Packet();
                    p.Write(slot==0?bad:1f);p.Write(slot==1?bad:2f);p.Write(7f);p.Write(8f);
                    var r=new Packet(p.ToArray());
                    Check(!CombatStateComponent.TryReadVector2(r,out _),"bad vector2 accepted");
                    Check(CombatStateComponent.TryReadVector2(r,out var next)&&next.x==7f&&next.y==8f,"stream misaligned after bad vector2");
                }
            }
            var wrapped=CombatStateComponent.NormalizeAngle(100090f);
            Check(wrapped>=0f&&wrapped<360f&&Math.Abs(wrapped-100090f%360f)<.01f,"positive angle wrap failed");
            var negWrapped=CombatStateComponent.NormalizeAngle(-100090f);
            Check(negWrapped>=0f&&negWrapped<360f,"negative angle wrap failed");
            Check(float.IsNaN(CombatStateComponent.NormalizeAngle(float.NaN)),"NaN should remain NaN");
            Check(!Hkmp.Fsm.PositionInterpolation.IsFinite(new UnityEngine.Vector3(float.NaN,0,0)));
            Check(!Hkmp.Fsm.PositionInterpolation.IsFinite(new UnityEngine.Vector3(0,float.PositiveInfinity,0)));
            Check(Hkmp.Fsm.PositionInterpolation.IsFinite(new UnityEngine.Vector3(1,-2,3)));
        });
        test("presentation malformed duplicate path nan and root pose rejected",()=>{
            var s=State();s.Nodes.Add(s.Nodes[1]);Rejected(s);s=State();s.Nodes[0].OwnPose=true;Rejected(s);
            s=State();s.Nodes[0].Sprites[0].Time=float.NaN;Rejected(s);s=State();s.Nodes[1].Particles[0]=4;Rejected(s);
            s=State();var bytes=s.Encode().ToArray().Concat(new byte[]{1}).ToArray();
            try{PresentationState.Decode(new Packet(bytes));throw new Exception("trailing bytes accepted");}catch(FormatException){}
        });
        test("presentation full snapshot retries compact independently from combat and actions",()=>{
            ServerUpdatePacket Batch(ushort seq,int n) {
                var p=new ServerUpdatePacket{Sequence=seq};var u=new ReliableEntityUpdate{Id=8,SceneName="Arena",Visit=2,Epoch=3};u.UpdateTypes.Add(EntityUpdateType.Data);
                foreach(var type in new[]{EntityComponentType.CombatState,EntityComponentType.Presentation,EntityComponentType.Fsm}){
                    var d=new EntityNetworkData{Type=type};d.Packet.Write(n);u.GenericData.Add(d);
                }
                var c=new PacketDataCollection<ReliableEntityUpdate>();c.DataInstances.Add(u);p.SetSendingPacketData(ServerUpdatePacketId.ReliableEntityUpdate,c);return p;
            }
            var p=Batch(8,8);for(ushort i=1;i<8;i++)p.SetLostReliableData(Batch(i,i));var wire=new Packet();p.CreatePacket(wire);
            var read=new ServerUpdatePacket();Check(read.ReadPacket(PacketManager.ReadDatagram(wire.ToArray())));
            var raw=(RawPacketDataCollection)read.GetPacketData()[ServerUpdatePacketId.ReliableEntityUpdate];
            var ds=raw.DataInstances.Cast<ReliableEntityUpdate>().SelectMany(u=>u.GenericData).ToArray();
            Check(ds.Count(d=>d.Type==EntityComponentType.Presentation)==1&&ds.Count(d=>d.Type==EntityComponentType.CombatState)==1&&ds.Count(d=>d.Type==EntityComponentType.Fsm)==8);
        });
    }
}
