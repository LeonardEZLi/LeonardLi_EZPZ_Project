Shader "Thirdmotion/URP Color Mask"
{
    Properties
    {
        [MainTexture] _BaseMap ("Main Texture", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1,1,1,1)
        _ColorMaskTex ("Color Mask", 2D) = "white" {}
        _RedColor ("Red Mask", Color) = (1,1,1,1)
        _GreenColor ("Green Mask", Color) = (0,0,0,1)
        _BlueColor ("Blue Mask", Color) = (0,0,0,1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.35
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        _Surface ("Surface Type", Float) = 0
        _Blend ("Blend Mode", Float) = 0
        _Cull ("Cull", Float) = 0
        _AlphaClip ("Alpha Clip", Float) = 0
        [HideInInspector] _SrcBlend ("Src Blend", Float) = 1
        [HideInInspector] _DstBlend ("Dst Blend", Float) = 0
        [HideInInspector] _ZWrite ("Z Write", Float) = 1
        [HideInInspector] _SpecColor ("Specular", Color) = (0.2,0.2,0.2,1)
        [HideInInspector] _EmissionColor ("Emission", Color) = (0,0,0,0)
        [HideInInspector] _Parallax ("Parallax", Float) = 0.005
        [HideInInspector] _OcclusionStrength ("Occlusion", Float) = 1
        [HideInInspector] _ClearCoatMask ("Clear Coat", Float) = 0
        [HideInInspector] _ClearCoatSmoothness ("Clear Coat Smoothness", Float) = 0
        [HideInInspector] _DetailAlbedoMapScale ("Detail Albedo Scale", Float) = 1
        [HideInInspector] _DetailNormalMapScale ("Detail Normal Scale", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "UniversalMaterialType"="Lit" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex LitPassVertex
            #pragma fragment ColorMaskFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _SPECULARHIGHLIGHTS_OFF
            #pragma shader_feature_local _ENVIRONMENTREFLECTIONS_OFF

            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            TEXTURE2D(_ColorMaskTex);
            SAMPLER(sampler_ColorMaskTex);
            float4 _ColorMaskTex_ST;
            half4 _RedColor;
            half4 _GreenColor;
            half4 _BlueColor;

            half4 ColorMaskFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SurfaceData surfaceData;
                InitializeStandardLitSurfaceData(input.uv, surfaceData);
                half3 source = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb;
                half3 mask = SAMPLE_TEXTURE2D(_ColorMaskTex, sampler_ColorMaskTex,
                    TRANSFORM_TEX(input.uv, _ColorMaskTex)).rgb;
                surfaceData.albedo = source * (mask.r * _RedColor.rgb +
                    mask.g * _GreenColor.rgb) + mask.b * _BlueColor.rgb;

                InputData inputData;
                InitializeInputData(input, surfaceData.normalTS, inputData);
                InitializeBakedGIData(input, inputData);
                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
