using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

public partial class WebGLRenderer
{
    private const string _vertex = """
        #version 410 core
        layout(location=0) in vec3 position;
        layout(location=1) in vec4 vertexColor;
        layout(location=2) in vec2 uv;
        layout(location=3) in mat4 instance;
        layout(location=7) in vec3 instanceColor;
        layout(location=8) in vec3 normal;
        uniform mat4 vp,world,view;
        uniform bool useColors,sprite,attenuate,smoothNormal;
        uniform vec2 anchor;
        uniform float pointDiameter;
        out vec3 p,norm,positionGeometry,instanceTint;
        out vec4 geometryColor;
        out vec4 tint;
        out vec2 tex;
        void main(){
            mat4 model=world*instance;
            p=(model*vec4(position,1.)).xyz;
            if(sprite){
                vec2 size=vec2(length(model[0].xyz),length(model[1].xyz));
                p=model[3].xyz+transpose(mat3(view))*vec3((position.xy+.5-anchor)*size,0.);
            }
            geometryColor=vertexColor;
            instanceTint=instanceColor;
            positionGeometry=position;
            tint=vec4(instanceColor,1.)*(useColors?vertexColor:vec4(1.));
            tex=uv;
            norm=smoothNormal?transpose(inverse(mat3(model)))*normal:vec3(0.);
            gl_Position=vp*vec4(p,1.);
            gl_PointSize=max(1.,pointDiameter/(attenuate?max(.001,gl_Position.w):1.));
        }
        """;

    private const string _fragment = """
        #version 410 core
        in vec3 p,norm,positionGeometry,instanceTint;
        in vec4 geometryColor;
        in vec4 tint;
        in vec2 tex;
        out vec4 result;
        uniform mat4 world;
        uniform vec3 eye,albedo,emission,ambient,ground,sky,pole;
        uniform float opacity,roughness,metalness,cutoff,exposure;
        uniform bool lit,mapped,points,relief,reflections,encode,filmic;
        uniform sampler2D diffuseMap,normalMap;
        uniform samplerCube environment;
        uniform sampler2DShadow shadowMap;
        uniform bool receiveShadow;
        uniform int shadowIndex;
        uniform mat4 lightProjection;
        uniform vec2 bias;
        uniform int count;
        float visibility(vec3 n){
            vec4 q=lightProjection*vec4(p+n*bias.y,1.);
            vec3 uv=q.xyz/q.w*.5+.5;
            if(any(lessThan(uv,vec3(0.)))||any(greaterThan(uv,vec3(1.))))return 1.;
            vec2 texel=1./vec2(textureSize(shadowMap,0));
            float factor=0.;
            for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)
                factor+=texture(shadowMap,vec3(uv.xy+texel*vec2(i,j),uv.z+bias.x));
            return factor/9.;
        }
        uniform vec4 lights[8],colors[8];
        uniform float decay[8];
        vec3 aces(vec3 c){
            const mat3 a=mat3(.59719,.076,.0284,.35458,.90834,.13383,.04823,.01566,.83777);
            const mat3 b=mat3(1.60475,-.10208,-.00327,-.53108,1.10813,-.07276,-.07367,-.00605,1.07602);
            vec3 v=a*(c*(exposure/.6));
            return clamp(b*((v*(v+.0245786)-.000090537)/(v*(.983729*v+.432951)+.238081)),0.,1.);
        }
        void main(){
            vec2 at=points?gl_PointCoord:tex;
            vec4 pixel=mapped?texture(diffuseMap,at):vec4(1.);
            float alpha=opacity*tint.a*pixel.a;
            if(alpha<cutoff)discard;
            vec3 base=albedo*tint.rgb*pixel.rgb;
            vec3 face=cross(dFdx(p),dFdy(p));
            vec3 n=dot(face,face)>1.e-28?normalize(face):vec3(0.,0.,1.);
            if(dot(norm,norm)>.000001)n=normalize(norm)*(gl_FrontFacing?1.:-1.);
            if(relief){
                vec3 t=dFdx(p)*dFdy(at).y-dFdy(p)*dFdx(at).y;
                if(dot(t,t)>1.e-15){
                    t=normalize(t);
                    n=normalize(mat3(t,cross(n,t),n)*(texture(normalMap,at).xyz*2.-1.));
                }
            }
            vec3 v=normalize(eye-p);
            vec3 lightEmission=emission;
            float surfaceMetalness=metalness,surfaceRoughness=roughness;
            // SURFACE
            vec3 c=lit?lightEmission+base*(ambient+mix(ground,sky,.5+.5*dot(n,pole))):base;
            for(int i=0;lit && i<count;i++){
                bool point=lights[i].w>0.;
                vec3 d=point?lights[i].xyz-p:lights[i].xyz;
                float dist=max(.0001,length(d));
                vec3 l=d/dist,h=normalize(v+l);
                float att=point?1./max(.01,pow(dist,decay[i])):1.;
                if(receiveShadow && i==shadowIndex)att*=visibility(n);
                float limit=colors[i].w;
                if(limit>0.) att*=pow(max(0.,1.-pow(dist/limit,4.)),2.);
                float nv=clamp(dot(n,v),.001,1.),nl=max(.0,dot(n,l)),nh=clamp(dot(n,h),0.,1.);
                float a2=pow(max(.06,surfaceRoughness),4.), k=pow(surfaceRoughness+1.,2.)/8.;
                float denom=1.+nh*nh*(a2-1.);
                vec3 f0=mix(vec3(.04),base,surfaceMetalness);
                vec3 f=f0+(1.-f0)*pow(1.-clamp(dot(v,h),0.,1.),5.);
                vec3 spec=f*a2/(12.56637*denom*denom*mix(nl,1.,k)*mix(nv,1.,k));
                c+=colors[i].rgb*att*nl*(base*(1.-surfaceMetalness)/3.14159+spec);
            }
            if(reflections)c+=textureLod(environment,reflect(-v,n),surfaceRoughness*6.).rgb*mix(vec3(.04),base,surfaceMetalness);
            c=max(vec3(0.),c);
            if(filmic)c=aces(c);
            if(encode)c=mix(12.92*c,1.055*pow(c,vec3(1./2.4))-.055,step(.0031308,c));
            result=vec4(c,alpha);
        }
        """;

    private void BindSurface(Material material, Object3D node, BufferGeometry geometry, Camera camera)
    {
        var standard = material as MeshStandardMaterial;
        var points = material as PointsMaterial;
        var sprite = node as Sprite;
        bool attenuate = points is { SizeAttenuation: true } && camera is PerspectiveCamera;
        double size = (points?.Size ?? 1) * (attenuate ? _viewport[3] * .5 : _pixelRatio);
        GL.Uniform1(_shader.Location("pointDiameter"), (float)size);
        GL.Uniform1(_shader.Location("cutoff"), (float)material.AlphaTest);
        GL.Uniform1(_shader.Location("exposure"), (float)ToneMappingExposure);
        GL.Uniform2(_shader.Location("anchor"), (float)(sprite?.Center.X ?? .5), (float)(sprite?.Center.Y ?? .5));
        Flag("filmic", material.ToneMapped && ToneMapping == ToneMapping.AcesFilmic);
        Flag("encode", OutputColorSpace == ColorSpace.Srgb);
        Flag("receiveShadow", _caster is not null && node is IMesh { ReceiveShadow: true });
        Flag("points", node is Points);
        Flag("attenuate", attenuate);
        Flag("sprite", sprite is not null);
        Flag("useColors", material.VertexColors && geometry.Attributes.ContainsKey("color"));
        Flag("smoothNormal", standard is { FlatShading: false } && geometry.Attributes.ContainsKey("normal"));
        Flag("mapped", material.Map is not null);
        Flag("reflections", standard?.EnvMap is not null);
        Flag("relief", standard?.NormalMap is not null);
        GL.Uniform1(_shader.Location("normalMap"), 1);
        GL.Uniform1(_shader.Location("environment"), 2);
        material.Map?.Bind();
        standard?.NormalMap?.Bind(1);
        standard?.EnvMap?.Bind(2);
        GL.ActiveTexture(TextureUnit.Texture0);
    }

    private void Flag(string name, bool value) => GL.Uniform1(_shader.Location(name), value ? 1 : 0);
}
