Shader "BigWorld/Learning/RampShader"
{
	Properties
	{
		[MainTexture]
		_BaseMap("Base Map", 2D)="white"{}
		
		[MainColor]
		_BaseColor("Base Color", Color) = (1, 1, 1, 1)
		
		[NoScaleOffset]
		_RampMap("Ramp Map", 2D) = "white"{}
		
    	_RampOffset("Ramp Offset", Range(-1, 1)) = 0

    	_RampStrength("Ramp Strength", Range(0, 1)) = 1
	}

	SubShader
	{
		Tags
		{
			"RenderPipeline"="UniversalPipeline"
			"RenderType"="Opaque"
			"Queue"="Geometry"
		}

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

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

			TEXTURE2D(_BaseMap);
			SAMPLER(sampler_BaseMap);

			TEXTURE2D(_RampMap);
			SAMPLER(sampler_RampMap);

			CBUFFER_START(UnityPerMaterial)

				float4 _BaseMap_ST;
				float4 _BaseColor;

    			float _RampOffset;
    			float _RampStrength;

			CBUFFER_END

			struct Attributes
			{
				float3 positionOS:POSITION;
				float3 normalOS:NORMAL;

				float2 uv:TEXCOORD0;
			};

			struct Varyings
			{
				float4 positionCS:SV_POSITION;
				float3 normalWS:TEXCOORD0;

				float2 uv:TEXCOORD1;
			};

			Varyings Vert(Attributes input)
			{
				Varyings output;

				output.positionCS=TransformObjectToHClip(input.positionOS);
				output.normalWS=TransformObjectToWorldNormal(input.normalOS);
				output.uv=TRANSFORM_TEX(input.uv, _BaseMap);

				return output;
			}

			half4 Frag(Varyings input):SV_Target
			{
				float3 normalWS = normalize(input.normalWS);

    			Light mainLight = GetMainLight();

    			float NdotL = dot(normalWS, mainLight.direction);

				half3 baseColor=SAMPLE_TEXTURE2D(
					_BaseMap,
					sampler_BaseMap,
					input.uv
				).rgb;
				
				baseColor*=_BaseColor.rgb;
				
				float halfLambert = NdotL * 0.5 + 0.5;
				
				float rampU = saturate(halfLambert + _RampOffset);
				
				float2 rampUV = float2(rampU, 0.5);
				
				half3 rampColor=SAMPLE_TEXTURE2D(
					_RampMap,
					sampler_RampMap,
					rampUV
				).rgb;


				half3 lighting = lerp(
    				half3(1.0, 1.0, 1.0),
    				rampColor,
    				_RampStrength
				);

				half3 finalColor=baseColor*lighting*mainLight.color;
				
				return half4(finalColor,1.0);
			}

			ENDHLSL
		}
	}
}