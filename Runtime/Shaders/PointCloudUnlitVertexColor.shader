Shader "PointCloud/UnlitVertexColor"
{
    // 点群を描くための最小限のシェーダ。
    // ライティングも影も計算せず、頂点に持たせた色をそのまま出すだけ。
    // URP 用に書いてあるので、Built-in RP ではピンクになる。

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;   // Meshに入れた頂点座標
                half4  color      : COLOR;      // Meshに入れた頂点カラー
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4  color       : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // 頂点をカメラから見た画面上の位置に変換する
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 何も計算せず、頂点の色をそのまま出す
                return IN.color;
            }

            ENDHLSL
        }
    }
}
