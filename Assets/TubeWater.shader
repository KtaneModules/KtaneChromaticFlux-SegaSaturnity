
Shader "Custom/TubeWater"
{
    Properties
    {
        _WaterColor ("Water Color", Color) = (0.02, 0.35, 0.8, 1)
        _WaterPlane ("Water Plane", Vector) = (0, 1, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
        }

        Cull Back
        ZWrite On

        CGPROGRAM

        #pragma surface surf Lambert

        #include "UnityCG.cginc"

        fixed4 _WaterColor;
        float4 _WaterPlane;

        struct Input
        {
            float3 worldPos;
        };

        void surf(Input IN, inout SurfaceOutput o)
        {
            float waterDistance = dot(_WaterPlane.xyz, IN.worldPos) - _WaterPlane.w;
			
            clip(-waterDistance);

            o.Albedo = _WaterColor.rgb;
            o.Alpha = 1;
        }

        ENDCG
    }

    Fallback "KT/Mobile/DiffuseTint"
}
