Shader "Hidden/RehabTrainer/BlazePosePreprocess"
{
    Properties
    {
        _MainTex ("Source Texture", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        // Pass 0: Orient + Mirror + Aspect-Preserving Letterbox into a square RenderTexture
        Pass
        {
            Name "Letterbox"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            // (scaleX, scaleY, offsetX, offsetY) mapping destination UV [0,1] -> content UV [0,1]
            float4 _LetterboxScaleOffset;
            // x = rotation in radians, y = flipX (0 or 1), z = flipY (0 or 1)
            float4 _OrientParams;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Map square output UV to letterboxed content UV
                float2 uv = (IN.uv - _LetterboxScaleOffset.zw) / _LetterboxScaleOffset.xy;

                // Outside letterbox bounds -> black padding
                if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                // Optional horizontal mirror in upright screen space (selfie view)
                if (_OrientParams.y > 0.5) uv.x = 1.0 - uv.x;

                // Rotate upright UV around center (0.5, 0.5) into raw sensor UV space
                float angle = _OrientParams.x;
                float s = sin(angle);
                float c = cos(angle);
                float2 centered = uv - 0.5;
                float2 rotated = float2(
                    centered.x * c - centered.y * s,
                    centered.x * s + centered.y * c
                ) + 0.5;

                // Optional raw sensor vertical mirror (WebCamTexture.videoVerticallyMirrored)
                if (_OrientParams.z > 0.5) rotated.y = 1.0 - rotated.y;

                if (rotated.x < 0.0 || rotated.x > 1.0 || rotated.y < 0.0 || rotated.y > 1.0)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, rotated);
            }
            ENDHLSL
        }

        // Pass 1: Rotated Square Affine ROI Crop from letterboxed square image (Top-Left normalized coords)
        Pass
        {
            Name "AffineCrop"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            // (centerX, centerY, boxSize, rotationRad) in Top-Left normalized image coordinates [0,1]
            float4 _RoiParams;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Convert Unity UV (bottom-left origin) to MediaPipe Top-Left coordinates
                float2 dstTL = float2(IN.uv.x, 1.0 - IN.uv.y);

                // Local offset inside the ROI square in [-0.5, 0.5] * boxSize
                float2 local = (dstTL - 0.5) * _RoiParams.z;

                // Rotate in Top-Left Y-down space
                float angle = _RoiParams.w;
                float s = sin(angle);
                float c = cos(angle);
                float2 rotated = float2(
                    local.x * c - local.y * s,
                    local.x * s + local.y * c
                );

                float2 srcTL = _RoiParams.xy + rotated;

                if (srcTL.x < 0.0 || srcTL.x > 1.0 || srcTL.y < 0.0 || srcTL.y > 1.0)
                {
                    return half4(0.0, 0.0, 0.0, 1.0);
                }

                // Back to Unity UV (bottom-left origin)
                float2 srcUV = float2(srcTL.x, 1.0 - srcTL.y);
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, srcUV);
            }
            ENDHLSL
        }
    }
}
