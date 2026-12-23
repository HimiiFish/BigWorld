Shader "BigWorld/Learning/FirstShaer"
{
	Properties
	{
		_BaseColor("Base Color", Color) = (1, 1, 1, 1)

		_ShadeColor("Shade Color", Color) = (0.5, 0.4, 0.7, 1)

    	_ShadowThreshold("Shadow Threshold", Range(-1, 1)) = 0

    	_ShadowSoftness("Shadow Softness", Range(0.001, 0.3)) = 0.02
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

			CBUFFER_START(UnityPerMaterial)

				float4 _BaseColor;
				float4 _ShadeColor;

    			float _ShadowThreshold;
    			float _ShadowSoftness;

			CBUFFER_END

			struct Attributes
			{
				float3 positionOS:POSITION;
				float3 normalOS:NORMAL;
			};

			struct Varyings
			{
				float4 positionCS:SV_POSITION;
				float3 normalWS:TEXCOORD0;
			};

			Varyings Vert(Attributes input)
			{
				Varyings output;

				output.positionCS=TransformObjectToHClip(input.positionOS);
				output.normalWS=TransformObjectToWorldNormal(input.normalOS);

				return output;
			}

			half4 Frag(Varyings input):SV_Target
			{
				float3 normalWS=normalize(input.normalWS);

				Light mainLight=GetMainLight();

				float3 lightDirWS=mainLight.direction;

				float NdotL=dot(normalWS,lightDirWS);

				float toon=smoothstep(_ShadowThreshold-_ShadowSoftness,_ShadowThreshold+_ShadowSoftness,NdotL);

				half3 shadeColor=_BaseColor.rgb*_ShadeColor.rgb;

				half3 litColor=_BaseColor.rgb;

				half3 fianlColor=lerp(shadeColor,litColor,toon);

				fianlColor*=mainLight.color;
				return half4(fianlColor,1.0);
			}

			ENDHLSL
		}
	}
}