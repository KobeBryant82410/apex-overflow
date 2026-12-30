using Godot;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

public partial class EngineProbe : Node3D
{
    private Node3D _turntable = null!;
    private int _frames;
    private bool _probeMode;
    private bool _selfTestMode;
    private int _selfTestExit;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        _probeMode = args.Contains("--probe");
        _selfTestMode = args.Contains("--selftest");

        if (_selfTestMode)
        {
            _selfTestExit = NativeSelfTest.Run(this);
            GD.Print($"[ApexSelfTest] exit={_selfTestExit}");
            GetTree().Quit(_selfTestExit);
            return;
        }

        BuildEnvironment();
        BuildLighting();
        BuildCamera();
        BuildPreviewSet();
        PrintEnvironmentReport();

        if (_probeMode)
        {
            GD.Print("[ApexNativeProbe] interactive render probe started");
        }
    }

    public override void _Process(double delta)
    {
        if (_turntable != null)
        {
            _turntable.RotateY((float)delta * 0.35f);
            _turntable.GetNode<Node3D>("EmissiveCore").RotateX((float)delta * 0.65f);
        }

        if (!_probeMode)
        {
            return;
        }

        _frames++;
        if (_frames >= 24)
        {
            GD.Print("[ApexNativeProbe] PASS: render loop completed 24 frames without errors");
            GetTree().Quit();
        }
    }

    private void BuildEnvironment()
    {
        var sky = new Sky
        {
            SkyMaterial = new ProceduralSkyMaterial
            {
                SkyTopColor = new Color(0.015f, 0.03f, 0.10f),
                SkyHorizonColor = new Color(0.11f, 0.19f, 0.36f),
                GroundBottomColor = new Color(0.015f, 0.02f, 0.04f),
                GroundHorizonColor = new Color(0.05f, 0.08f, 0.16f),
                SunAngleMax = 8.0f,
                SunCurve = 0.12f,
            },
        };

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.72f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 1.05f,
            GlowEnabled = true,
            GlowIntensity = 0.85f,
            GlowBloom = 0.18f,
            SsaoEnabled = true,
            SsaoIntensity = 1.8f,
            SsrEnabled = true,
            SsrMaxSteps = 96,
            FogEnabled = true,
            FogLightColor = new Color(0.10f, 0.16f, 0.30f),
            FogDensity = 0.0045f,
            FogSkyAffect = 0.25f,
        };

        AddChild(new WorldEnvironment { Environment = environment });
    }

    private void BuildLighting()
    {
        var key = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-48.0f, -38.0f, 0.0f),
            LightColor = new Color(0.66f, 0.80f, 1.0f),
            LightEnergy = 1.35f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 80.0f,
            DirectionalShadowFadeStart = 0.82f,
        };
        AddChild(key);

        var rim = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-18.0f, 142.0f, 0.0f),
            LightColor = new Color(1.0f, 0.26f, 0.62f),
            LightEnergy = 0.95f,
            ShadowEnabled = false,
        };
        AddChild(rim);
    }

    private void BuildCamera()
    {
        var camera = new Camera3D
        {
            Position = new Vector3(7.8f, 4.4f, 9.6f),
            Fov = 48.0f,
            Near = 0.08f,
            Far = 3000.0f,
            Current = true,
        };
        AddChild(camera);
        camera.LookAt(new Vector3(0.0f, 1.35f, 0.0f), Vector3.Up);
    }

    private void BuildPreviewSet()
    {
        var floorMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.025f, 0.035f, 0.060f),
            Metallic = 0.82f,
            Roughness = 0.22f,
        };
        var floor = new MeshInstance3D
        {
            Name = "WetAsphaltProbe",
            Mesh = new PlaneMesh { Size = new Vector2(34.0f, 34.0f) },
            MaterialOverride = floorMaterial,
            Position = new Vector3(0.0f, -0.02f, 0.0f),
        };
        AddChild(floor);

        _turntable = new Node3D { Name = "Turntable" };
        AddChild(_turntable);

        var metal = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.055f, 0.075f, 0.11f),
            Metallic = 0.92f,
            Roughness = 0.18f,
        };
        var tower = new MeshInstance3D
        {
            Name = "HighPolyTowerProbe",
            Mesh = new BoxMesh { Size = new Vector3(2.2f, 4.8f, 2.2f) },
            MaterialOverride = metal,
            Position = new Vector3(-2.8f, 2.4f, 0.0f),
        };
        _turntable.AddChild(tower);

        var neonA = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.02f, 0.12f, 0.16f),
            EmissionEnabled = true,
            Emission = new Color(0.18f, 0.88f, 1.0f),
            EmissionEnergyMultiplier = 5.5f,
            Roughness = 0.25f,
        };
        var cyanBar = new MeshInstance3D
        {
            Name = "CyanNeonProbe",
            Mesh = new BoxMesh { Size = new Vector3(0.14f, 3.6f, 0.14f) },
            MaterialOverride = neonA,
            Position = new Vector3(-1.55f, 2.4f, 1.16f),
        };
        _turntable.AddChild(cyanBar);

        var neonB = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.16f, 0.02f, 0.09f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.20f, 0.58f),
            EmissionEnergyMultiplier = 5.0f,
            Roughness = 0.25f,
        };
        var magentaRing = new MeshInstance3D
        {
            Name = "MagentaRingProbe",
            Mesh = new TorusMesh
            {
                InnerRadius = 0.70f,
                OuterRadius = 1.15f,
                Rings = 96,
                RingSegments = 24,
            },
            MaterialOverride = neonB,
            Position = new Vector3(2.6f, 2.8f, 0.0f),
        };
        _turntable.AddChild(magentaRing);

        var coreMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.08f, 0.10f, 0.16f),
            Metallic = 0.72f,
            Roughness = 0.16f,
            EmissionEnabled = true,
            Emission = new Color(0.10f, 0.28f, 0.58f),
            EmissionEnergyMultiplier = 0.7f,
        };
        var core = new MeshInstance3D
        {
            Name = "EmissiveCore",
            Mesh = new SphereMesh
            {
                Radius = 0.82f,
                Height = 1.64f,
                RadialSegments = 96,
                Rings = 48,
            },
            MaterialOverride = coreMaterial,
            Position = new Vector3(2.6f, 2.8f, 0.0f),
        };
        _turntable.AddChild(core);
    }

    private void PrintEnvironmentReport()
    {
        var version = Engine.GetVersionInfo();
        var triangles = CountTriangles(_turntable.GetNode<MeshInstance3D>("EmissiveCore").Mesh);
        GD.Print($"[ApexNativeProbe] engine={version["string"]} renderer={RenderingServer.GetCurrentRenderingMethod()} " +
                 $"adapter={RenderingServer.GetVideoAdapterName()} vendor={RenderingServer.GetVideoAdapterVendor()} " +
                 $"display={DisplayServer.GetName()} probe_mesh_triangles={triangles}");
    }

    private static int CountTriangles(Mesh mesh)
    {
        var faces = mesh.GetFaces();
        return faces.Length / 3;
    }
}
