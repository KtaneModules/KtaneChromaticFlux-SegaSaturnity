Shader "Custom/WaterSurface"
{
    Properties
    {
        _SurfaceColor ("Surface Color", Color) = (0.1, 0.5, 0.95, 1)
        _HighlightColor ("Wave Highlight Color", Color) = (0.7, 0.92, 1.0, 1)

        _WaveStrength ("Wave Strength", Range(0, 1)) = 0.35
        _WaveSpeed ("Wave Speed", Range(0, 5)) = 1.5
        _WaveScale ("Wave Scale", Range(1, 50)) = 18
        _RippleStrength ("Ripple Strength", Range(0, 1)) = 0.25
        _SloshIntensity ("Slosh Intensity", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry+1"
            "RenderType" = "Opaque"
        }

        Cull Off
        ZWrite On
        ZTest LEqual

        CGPROGRAM

        #pragma surface surf Lambert

        #include "UnityCG.cginc"

        fixed4 _SurfaceColor;
        fixed4 _HighlightColor;
        float _WaveStrength;
        float _WaveSpeed;
        float _WaveScale;
        float _RippleStrength;
        float _SloshIntensity;

        struct Input
        {
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        float EvalWaveHeight(float2 xz, float time)
        {
            float2 p = xz * _WaveScale;

            float wave1 = sin(p.x + time * 1.1);
            float wave2 = sin(p.y * 1.35 - time * 0.85);
            float wave3 = sin((p.x * 0.75 + p.y * 0.85) + time * 1.25);
            float wave4 = cos((p.x - p.y) * 1.6 - time * 1.55);

            return (wave1 + wave2 + wave3 + wave4) * 0.25;
        }

		//Black magic
        void surf(Input IN, inout SurfaceOutput o)
        {
            float time = _Time.y * _WaveSpeed;
            float sloshBoost = 1.0 + max(0.0, _SloshIntensity) * 1.5;
            float effectiveStrength = _WaveStrength * sloshBoost;

            float2 xz = IN.worldPos.xz;
            float eps = 0.02;

            float hCenter = EvalWaveHeight(xz, time);
            float hX = EvalWaveHeight(xz + float2(eps, 0.0), time);
            float hZ = EvalWaveHeight(xz + float2(0.0, eps), time);

            float dHx = (hX - hCenter) / eps;
            float dHz = (hZ - hCenter) / eps;

            float3 baseWorldNormal = normalize(WorldNormalVector(IN, float3(0, 0, 1)));
            float3 rippleWorldNormal = normalize(baseWorldNormal + float3(-dHx, 0.0, -dHz) * effectiveStrength * 0.05);

            o.Normal = normalize(mul((float3x3)UNITY_MATRIX_V, rippleWorldNormal));

            float crest = saturate(hCenter * 0.5 + 0.5);
            float shimmer = hCenter * _RippleStrength * sloshBoost;

            fixed3 col = lerp(_SurfaceColor.rgb, _HighlightColor.rgb, crest * saturate(_WaveStrength * 1.5));
            col += shimmer * 0.15;

            o.Albedo = saturate(col);
            o.Alpha = _SurfaceColor.a;
        }

        ENDCG
    }

    Fallback "KT/Mobile/DiffuseTint"
}