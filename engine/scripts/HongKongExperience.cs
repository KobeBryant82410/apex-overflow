using Godot;
using System.Collections.Generic;
namespace ApexOverflowNative;

internal sealed class HarbourTime : IHongKongSettingsProvider
{
    internal static readonly HarbourTime Instance = new();
    internal bool Day = System.Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--hk-day");
    internal bool IsDay => Day;
    internal void SetDay(bool day)
    {
        if (Day == day) return;
        Day = day;
        HongKongSettingsBridge.NotifyChanged();
    }
    public string Title => "香港 · 中环穿城";
    public string Detail => Day ? "当前：白天 · 发车时生效" : "当前：夜晚 · 发车时生效";
    public string ActionText => Day ? "切换到夜晚" : "切换到白天";
    public bool CanActivate => true;
    public void Activate() { Day = !Day; HongKongSettingsBridge.NotifyChanged(); }
}

public sealed partial class GameRoot
{
    private Label _hkCaption = null!;
    private readonly HashSet<int> _hkPassed = new();
    private float _hkAge, _hkPrevious;
    // Approach stations along the TD loop. Separate adjacent towers and show IFC1 before the underpass.
    private static readonly (float S,string Name)[] HarbourNames = [
        (270,"国际金融中心一期"),(1010,"中环中心"),(1540,"怡和大厦"),(1690,"汇丰总行"),
        (1920,"长江集团中心"),(2050,"中银大厦"),(2210,"力宝中心"),(3100,"合和中心"),
        (3690,"中环广场"),(3930,"香港会议展览中心"),(10690,"香港文化中心"),(10840,"尖沙咀钟楼"),
        (11740,"戏曲中心"),(13590,"朗豪坊"),(15760,"环球贸易广场"),(15950,"M+ 博物馆"),
        (16130,"香港故宫文化博物馆"),(20570,"国际金融中心二期"),(20700,"中环摩天轮")];

    private void UpdateHarbourCaption(float s,float dt)
    {
        if (_world?.Def.Id != "hongkong") { _hkCaption.Visible=false; return; }
        if (_hkPrevious>HongKongCircuit.Length-50 && s<50) _hkPassed.Clear();
        _hkPrevious=s;
        if (dt<=0) return;
        _hkAge+=dt;
        if (_hkAge>=2.4f && !_world.IsInsideTunnel(s))
        {
            for (int i=0;i<HarbourNames.Length;i++)
            {
                var item=HarbourNames[i];
                if (s<item.S || s>item.S+100 || !_hkPassed.Add(i)) continue;
                _hkCaption.Text=item.Name;
                _hkAge=0;
                break;
            }
        }
        _hkCaption.Visible=_hkAge<2.4f && !_world.IsInsideTunnel(s);
        float opacity=Mathf.SmoothStep(0,1,Mathf.Clamp(Mathf.Min(_hkAge,2.4f-_hkAge)/.55f,0,1));
        _hkCaption.Modulate=new Color(1,1,1,.62f*opacity);
    }

    private readonly List<(string Id,float S,Vector3 Target)> _hkViews=new();
    private int _hkView=-1;
    private bool _hkViewKey;
    private readonly bool _hkReview=System.Array.Exists(OS.GetCmdlineUserArgs(),arg=>arg=="--hk-review");

    private void HarbourView()
    {
        if(_world?.Def.Id!="hongkong" || _physics==null)return;
        if(_hkViews.Count==0)
            foreach(var f in HongKongWorkshop.Rows("routes/harbour-views.csv"))
                _hkViews.Add((f[0],f[1].ToFloat(),new(f[2].ToFloat(),f[4].ToFloat(),f[3].ToFloat())));
        bool review=_hkReview && _captureFrame>0 && _frameCounter>=12;
        if(review)
        {
            int index=(_frameCounter-12)/7;
            if(index>=_hkViews.Count)return;
            _hkView=index;
            if((_frameCounter-12)%7==6)
            {
                string file=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_screenshotPath)??"",_hkViews[index].Id+".png");
                using var image=GetViewport().GetTexture().GetImage();
                GD.Print($"[HarbourView] {index} {image.SavePng(file)}");
            }
        }
        else
        {
            bool held=Input.IsKeyPressed(Key.V);
            if(!held || _world.IsInsideTunnel(_physics.Proj.S)){_hkViewKey=false;return;}
            if(!_hkViewKey)
            {
                float best=float.MaxValue;
                for(int i=0;i<_hkViews.Count;i++)
                {
                    float gap=Mathf.Abs(_hkViews[i].S-_physics.Proj.S);
                    gap=Mathf.Min(gap,_world.Route.Length-gap);
                    if(gap<best){best=gap;_hkView=i;}
                }
            }
            _hkViewKey=true;
        }
        if(_hkView<0)return;
        var view=_hkViews[_hkView];
        _camera.Position=(review?_world.Route.SamplePosition(view.S):_physics.Position)+Vector3.Up*3.35f;
        _camera.LookAt(view.Target,Vector3.Up);
        _camera.Fov=59;
    }
}
