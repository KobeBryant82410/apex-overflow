using Godot;

namespace ApexOverflowNative;

internal static class HarbourSigns
{
    private static readonly (string English,string Chinese,string Other,string Second)[] Places =
    [
        ("Man Yiu Street","民 耀 街","Central","中 環"),
        ("Chater Road","遮 打 道","Admiralty","金 鐘"),
        ("Hennessy Road","軒 尼 詩 道","Wan Chai","灣 仔"),
        ("Convention Avenue","會 議 道","Cross Harbour Tunnel","海 底 隧 道"),
        ("Chatham Road South","漆 咸 道 南","Tsim Sha Tsui","尖 沙 咀"),
        ("Canton Road","廣 東 道","Ferry Street","渡 船 街"),
        ("Cherry Street","櫻 桃 街","West Kowloon","西 九 龍"),
        ("West Kowloon Highway","西 九 龍 公 路","Western Crossing","西 區 海 底 隧 道")
    ];
    internal static CheckpointGate Build(CheckpointGate gate)
    {
        var info=gate.Info;
        info.PostRadius=.32f; info.PostHeight=9.25f; info.ArchClearance=5.82f;
        var metal=new MeshBatch();var face=new MeshBatch();var lights=new MeshBatch();
        Color steel=new("#87929c"), rim=new("#e3ecec"), bolt=new("#485765"),blue=new("#054789");
        float span=info.HalfSpan;
        void Beam(Vector3 a,Vector3 b,float radius)
        {
            var v=(b-a).Normalized();var u=v.Cross(Vector3.Up).Normalized();var w=v.Cross(u);
            Vector3 Edge(int i)=>radius*(u*Mathf.Cos(i*Mathf.Tau/16)+w*Mathf.Sin(i*Mathf.Tau/16));
            for(int i=0;i<16;i++) metal.Quad(a+Edge(i),b+Edge(i),b+Edge(i+1),a+Edge(i+1),steel);
        }
        foreach(int side in new[]{-1,1})
        {
            float x=span*side;
            metal.Cylinder(new(x,-.32f,0),.26f,.21f,9.58f,48,steel);
            for(int i=0;i<6;i++)
            {
                float y=i==0?.08f:5.6f+i*.68f;
                metal.Cylinder(new(x,y,0),.32f,.32f,.075f,48,rim);
                for(int j=0;j<12;j++)metal.Cylinder(new(x+.281f*Mathf.Cos(j*Mathf.Pi/6),y+.075f,.281f*Mathf.Sin(j*Mathf.Pi/6)),.024f,.024f,.04f,10,bolt);
            }
            metal.Box(new(x,.38f,0),new(.62f,.82f,.7f),new("#babab2"));
            for(int j=0;j<4;j++)metal.Box(new(x,.16f+j*.18f,-.36f),new(.61f,.17f,.035f),j%2==0?new("#ffd33a"):new("#1a2124"));
        }
        foreach(float z in new[]{-.24f,.24f})
        {
            foreach(float y in new[]{6.21f,8.78f}) Beam(new(-span,y,z),new(span,y,z),.105f);
            for(int i=0;i<18;i++)
            {
                float x=-span+i*span/9f;
                Beam(new(x,6.21f,z),new(x+span/9,8.78f,z),.047f);
                Beam(new(x,8.78f,z),new(x+span/9,6.21f,z),.047f);
            }
        }
        var dest=Places[info.Index];
        void Text(string text,float x,float y,float height)
        {
            var font=AppFonts.SansBold;
            float width=font.GetStringSize(text,HorizontalAlignment.Left,-1,88).X;
            gate.AddChild(new Label3D{Text=text,Font=font,FontSize=88,PixelSize=Mathf.Min(height/88,5.54f/width),
                Position=new(x,y,-.687f),Rotation=new(0,Mathf.Pi,0),DoubleSided=false,OutlineSize=0,VisibilityRangeEnd=280});
        }
        for(int i=0;i<2;i++)
        {
            float x=i==0?3.08f:-3.08f;
            metal.Box(new(x,7.54f,-.42f),new(6.1f,3.45f,.17f),steel);
            face.Box(new(x,7.54f,-.535f),new(6.04f,3.39f,.07f),rim);
            face.Box(new(x,7.54f,-.60f),new(5.88f,3.23f,.075f),blue);
            Text(i==0?dest.English:dest.Other,x,8.54f,.62f);
            Text(i==0?dest.Chinese:dest.Second,x,7.6f,.71f);
            face.Box(new(x,6.76f,-.653f),new(.18f,.49f,.025f),Colors.White);
            face.Tri(new(x-.47f,6.64f,-.67f),new(x+.47f,6.64f,-.67f),new(x,6.15f,-.67f),Colors.White,Vector3.Forward);
            for(int j=0;j<9;j++)
            {
                float u=x+(j-4)*.68f;
                metal.Box(new(u,7.54f,-.31f),new(.057f,3.4f,.11f),rim);
                for(int k=0;k<8;k++)metal.Cylinder(new(u,6.01f+k*.42f,-.24f),.024f,.024f,.035f,12,bolt);
            }
            for(int j=-1;j<=1;j++)
            {
                metal.Box(new(x+j*1.85f,9.38f,-.8f),new(.085f,.09f,1.7f),steel);
                metal.Box(new(x+j*1.85f,9.32f,-1.55f),new(.87f,.15f,.28f),bolt);
                lights.Box(new(x+j*1.85f,9.23f,-1.55f),new(.8f,.04f,.23f),Colors.White);
            }
        }
        metal.Commit(gate,"GantrySteel",MeshBatch.VertexColorMaterial(.48f,.46f));
        var sheeting=MeshBatch.VertexColorMaterial(.58f);sheeting.ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded;
        face.Commit(gate,"ReflectivePanels",sheeting,false);
        var light=MeshBatch.EmissiveMaterial(Colors.White,1.3f);
        lights.Commit(gate,"PanelLamps",light,false);
        gate.BindLabelState(Colors.White,Colors.White,Colors.White,Colors.White,null,null,null,null);
        gate.BindLightMaterials(light,light,light);
        gate.TriangleCount=RuntimeAssets.CountTriangles(gate);
        return gate;
    }
}
