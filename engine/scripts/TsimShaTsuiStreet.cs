using Godot;

namespace ApexOverflowNative;

// Small, shared-material street props. Local +Z follows the course, +X is camera left.
internal static class TsimShaTsuiStreet
{
    private static readonly Color Steel = new("#98a3ab"), Glass = new("#182d3e"),
        Cream = new("#fff1cc"), Red = new("#d42132"), Jade = new("#08776a"), Gold = new("#ffb833");

    private sealed class Site(RaceWorld world, float station, float offset, Material material)
    {
        private readonly Vector3 _forward = world.Route.SampleTangent(station);
        private readonly Vector3 _origin = world.Route.SamplePosition(station);
        private readonly MeshBatch _mesh = new();
        private Vector3 X => Vector3.Up.Cross(_forward);
        private float Yaw => Mathf.Atan2(_forward.X, _forward.Z);
        private Vector3 P(float x, float y, float z) => _origin + X * (offset + x) + Vector3.Up * (y - 0.1f) + _forward * z;
        private void Box(float x, float y, float z, float w, float h, float d, Color c) =>
            _mesh.Box(P(x,y,z), new(w,h,d), c, Yaw);
        private void Text(Vector3 p, Vector3 normal, string value, float height, Color color)
        {
            world.AddChild(new Label3D
            {
                Position = p, Rotation = new(0, Mathf.Atan2(normal.X, normal.Z), 0),
                Font = AppFonts.SansBold, FontSize = 64, PixelSize = height / 64f, Text = value,
                Modulate = color, DoubleSided = false, OutlineSize = 0, VisibilityRangeEnd = 215,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        public void Arcade(int first)
        {
            string[] names = ["海景茶餐廳","金記燒味","港灣冰室","永安藥房","新星餅家","美都茶樓","明記麵家","九龍押"];
            Color[] paint = [Jade,Red,new("#194784"),new("#a21a37")];
            int side = Mathf.Sign(offset);
            // Paved footway, granite kerb and the contrasting strip in front of the arcade.
            Box(-3.9f*side,.05f,0,4.4f,.21f,27.8f,new("#98796b"));
            Box(-5.85f*side,.09f,0,.34f,.2f,27.9f,Steel);
            Box(-4.2f*side,.16f,0,.29f,.03f,27.7f,new("#d8ad57"));
            Box(0,2.55f,0,4,5.3f,26,new("#c3b7a4"));
            Box(0,5.28f,0,4.4f,.21f,26.3f,Steel);
            for(int i=0;i<4;i++)
            {
                float z=(i-1.5f)*6.5f;
                string name=names[(first+i)%names.Length];
                Color c=paint[(first+i)%paint.Length];
                Box(-2.04f*side,1.57f,z,.14f,3.1f,6.05f,Glass);
                Box(-2.14f*side,.5f,z,.16f,.74f,5.92f,c);
                Box(-2.14f*side,2.74f,z,.16f,.13f,5.94f,Cream);
                for(int j=0;j<3;j++) Box(-2.13f*side,1.24f+j*.38f,z+1.45f,.08f,.21f,2.58f,
                    j==1 ? new("#b27241") : new("#cda67a"));
                for(int j=-2;j<=2;j++) Box(-2.14f*side,1.55f,z+j*1.45f,.1f,3.12f,.07f,Steel);
                Box(-2.14f*side,3.95f,z,.35f,1.4f,6.38f,c);
                Text(P(-2.35f*side,3.96f,z),-X*side,name,.91f,Cream);
                for(int j=0;j<12;j++) Box(-2.74f*side,3.12f,z+(j-5.5f)*.51f,1.52f,.2f,.51f,j%2==0?Cream:c);
                if(i%2!=0) continue;
                foreach(float y in new[]{4.3f,5.06f}) Box(-3.3f*side,y,z,2.7f,.1f,.1f,Steel);
                Box(-4.53f*side,5.8f,z,1.58f,5.45f,.38f,Cream);
                Box(-4.53f*side,5.8f,z-.2f,1.43f,5.29f,.06f,c);
                Text(P(-4.53f*side,5.8f,z-.26f),-_forward,string.Join("\n",name.ToCharArray()),.75f,Cream);
            }
            _mesh.Commit(world,"KowloonShops",material).VisibilityRangeEnd=310;
        }
    }

    internal static void Build(RaceWorld world)
    {
        var material=MeshBatch.VertexColorMaterial(.62f);
        Site At(float s,float x=0) => new(world,s,x,material);
        HarbourVerge.Build(world);
        At(1614,-14.6f).Arcade(0);
        At(1815,-14.6f).Arcade(4);
        At(2335,14.6f).Arcade(2);
        At(7500,-14.6f).Arcade(5);
        At(8110,14.6f).Arcade(3);
        At(8560,-14.6f).Arcade(6);
    }
}
