struct VSInput {
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float2 Texcoord : TEXCOORD0;
};

struct PSInput {
    float4 Position : SV_POSITION;
    float3 Normal : NORMAL;
    float2 Texcoord : TEXCOORD0;
};

cbuffer params : register(b0) {
    float4x4 worldViewProjection;
};

Texture2D<float4> Texture: register(t0); 
Texture2D<float4> SpecTexture: register(t1);
SamplerState TextureSampler: register(s0);

PSInput VSMain(in VSInput input) {
    PSInput result;
    result.Position = mul(worldViewProjection, float4(input.Position, 1.0f));
    result.Normal = input.Normal;
    result.Texcoord = input.Texcoord;
    return result;
}

float4 PSMain(in PSInput input) : SV_TARGET{
    float4 tex = Texture.Sample(TextureSampler, input.Texcoord);
    if (tex.a < 0.05f) discard;
    float3 n = normalize(input.Normal);
    float3 lightDir = normalize(float3(0.4f, 1.0f, 0.3f));
    float ndl = saturate(dot(n, lightDir));
    float3 viewDir = normalize(float3(0.2f, 0.5f, 1.0f));
    float3 h = normalize(lightDir + viewDir);
    float specMap = SpecTexture.Sample(TextureSampler, input.Texcoord).r;
    float spec = pow(saturate(dot(n, h)), 24.0f) * (0.15f + specMap * 0.85f);
    float3 color = tex.rgb * (0.25f + ndl * 0.75f) + spec.xxx * 0.4f;
    return float4(color, tex.a);
}
