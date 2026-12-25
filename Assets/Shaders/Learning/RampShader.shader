Shader "BigWorld/Learning/RampShader"
{
	Properties
	{
		[MainTexture]
		_BaseMap("Base Map", 2D)="white"{}
		
		[MainColor]
		_BaseColor("Base Color", Color) = (1, 1, 1, 1)

		[Normal]
		_NormalMap("Normal Map", 2D) = "bump" {}

		_NormalStrength("Normal Strength", Range(0, 2)) = 1
		
		[NoScaleOffset]
		_RampMap("Ramp Map", 2D) = "white"{}
		
    	_RampOffset("Ramp Offset", Range(-1, 1)) = 0

    	_RampStrength("Ramp Strength", Range(0, 1)) = 1

		_ShadowRampU("Shadow Ramp U",Range(0,1))=0.25

		_ShadowStrength("Shadow Strength",Range(0,1))=1
	}

	SubShader
	{
		Tags
		{
			"RenderPipeline"="UniversalPipeline"
			"RenderType"="Opaque"
			"Queue"="Geometry"
		}

		HLSLINCLUDE

		#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

		CBUFFER_START(UnityPerMaterial)

			float4 _BaseMap_ST;
			float4 _NormalMap_ST
			float4 _BaseColor;

			float _RampOffset;
			float _RampStrength;

			float _ShadowRampU;
			float _ShadowStrength;

		CBUFFER_END

		ENDHLSL

		Pass
		{
			Name "Forward"

			Tags
			{
				"LightMode"="UniversalForwardOnly"
			}

			Cull Back
            ZWrite On
            ZTest LEqual

			HLSLPROGRAM

			#pragma vertex Vert
			#pragma fragment Frag

			#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN

			#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

			TEXTURE2D(_BaseMap);
			SAMPLER(sampler_BaseMap);

			TEXTURE2D(_RampMap);
			SAMPLER(sampler_RampMap);

			struct Attributes
			{
				float3 positionOS:POSITION;
				float3 normalOS:NORMAL;
				float4 tangentOS:TANGENT;
				float2 uv:TEXCOORD0;
			};

			struct Varyings
			{
				float4 positionCS:SV_POSITION;
				float3 normalWS:TEXCOORD0;
				float2 uv:TEXCOORD1;
				float3 positionWS:TEXCOORD2;
				float4 tangentWS:TEXCOORD3;
			};

			Varyings Vert(Attributes input)
			{
				Varyings output;

				VertexPositionInputs positionInputs=GetVertexPositionInputs(input.positionOS);

				output.positionCS=positionInputs.positionCS;
				output.positionWS=positionInputs.positionWS;
				output.normalWS=TransformObjectToWorldNormal(input.normalOS);

				float3 tangentWS=TransformObjectToWorldDir(input.tangentOS.xyz);

				float tangentSign=input.tangentOS.w*GetOddNegativeScale();

				output.tangentWS=float4(tangentWS,tangentSign);

				output.uv=TRANSFORM_TEX(input.uv, _BaseMap);

				return output;
			}

			half3 SampleRamp(float rampU)
			{
				float2 rampUV=float2(rampU,0.5);

				return SAMPLE_TEXTURE2D(_RampMap,sampler_RampMap,rampUV).rgb;
			}

			// half4 Frag(Varyings input):SV_Target
			// {
			// 	float3 normalWS = normalize(input.normalWS);

			// 	float4 shadowCoord=TransformWorldToShadowCoord(input.positionWS);

    		// 	Light mainLight = GetMainLight(shadowCoord,input.positionWS,half4(1.0,1.0,1.0,1.0));

    		// 	float NdotL = dot(normalWS, mainLight.direction);

			// 	half3 baseColor=SAMPLE_TEXTURE2D(
			// 		_BaseMap,
			// 		sampler_BaseMap,
			// 		input.uv
			// 	).rgb;
				
			// 	baseColor*=_BaseColor.rgb;
				
			// 	float halfLambert = NdotL * 0.5 + 0.5;
				
			// 	float rampU = saturate(halfLambert + _RampOffset);

			// 	float shadeU=min(rampU,_ShadowRampU);

			// 	half3 litRamp=SampleRamp(rampU);

			// 	half3 shadowRamp=SampleRamp(shadeU);

			// 	half shadow=lerp(1.0h,mainLight.shadowAttenuation,_ShadowStrength);
				
			// 	half3 rampColor=lerp(shadowRamp,litRamp,shadow);

			// 	half3 lighting = lerp(
    		// 		half3(1.0, 1.0, 1.0),
    		// 		rampColor,
    		// 		_RampStrength
			// 	);

			// 	half3 finalColor=baseColor*lighting*mainLight.color;
				
			// 	return half4(finalColor,1.0);
			// }

			half4 Frag(Varyings input) : SV_Target
			{
    			float3 N = normalize(input.normalWS);

    			return half4(N * 0.5 + 0.5, 1.0);
			}

			ENDHLSL
		}

		Pass
		{
			Name "ShadowCaster"

			Tags
			{
				"LightMode"="ShadowCaster"
			}

			Cull Back
			ZWrite On
			ZTest LEqual
			ColorMask 0

			HLSLPROGRAM
			#pragma vertex ShadowVert
			#pragma fragment ShadowFrag

			#pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

			float3 _LightDirection;
			float3 _LightPosition;

			struct ShadowAttributes
			{
				float3 positionOS:POSITION;
				float3 normalOS:NORMAL;
			};

			struct ShadowVaryings
			{
				float4 positionCS:SV_POSITION;
			};

			ShadowVaryings ShadowVert(ShadowAttributes input)
			{
				ShadowVaryings output;

				float3 positionWS=TransformObjectToWorld(input.positionOS);

				float3 normalWS=TransformObjectToWorldNormal(input.normalOS);

				#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
				float3 lightDirectionWS=normalize(_LightPosition-positionWS);
				#else
				float3 lightDirectionWS=_LightDirection;
				#endif

				float3 biasedPositionWS=ApplyShadowBias(positionWS,normalWS,lightDirectionWS);

				float4 positionCS=TransformWorldToHClip(biasedPositionWS);

				output.positionCS=ApplyShadowClamping(positionCS);

				return output;
			}

			half4 ShadowFrag(ShadowVaryings input):SV_Target
			{
				return 0;
			}

			ENDHLSL

		}
	}
}