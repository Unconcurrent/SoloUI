using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

public partial class WebGLRenderer
{
    private const string _wideVertex = """
        #version 410 core
        layout(location=0) in vec3 startPosition;
        layout(location=1) in vec3 endPosition;
        layout(location=2) in vec3 startColor;
        layout(location=3) in vec3 endColor;
        uniform mat4 mvp;
        uniform vec2 resolution;
        uniform float width;
        uniform bool useColors;
        noperspective out vec2 along;
        flat out float span;
        out vec3 tint;
        void main(){
            vec4 a=mvp*vec4(startPosition,1.), b=mvp*vec4(endPosition,1.);
            float da=a.z+a.w, db=b.z+b.w;
            if(da<0. && db<0.){ gl_Position=vec4(2.,2.,2.,1.); return; }
            vec3 ca=startColor, cb=endColor;
            if(da<0.){ float t=da/(da-db); a=mix(a,b,t); ca=mix(ca,cb,t); }
            if(db<0.){ float t=db/(db-da); b=mix(b,a,t); cb=mix(cb,ca,t); }
            vec2 delta=(b.xy/b.w-a.xy/a.w)*resolution*.5;
            span=length(delta);
            vec2 axis=span>.0001?delta/span:vec2(1.,0.);
            float r=.5*width+1.;
            bool last=gl_VertexID>=2;
            float side=(gl_VertexID%2==0?-1.:1.)*r;
            vec4 p=last?b:a;
            p.xy+=(axis*(last?r:-r)+vec2(-axis.y,axis.x)*side)*2.*p.w/resolution;
            gl_Position=p;
            along=vec2(last?span+r:-r,side);
            tint=useColors?(last?cb:ca):vec3(1.);
        }
        """;

    private const string _wideFragment = """
        #version 410 core
        noperspective in vec2 along;
        flat in float span;
        in vec3 tint;
        uniform vec3 albedo;
        uniform float width, opacity;
        uniform bool encode;
        out vec4 result;
        void main(){
            float distanceToLine=length(vec2(along.x-clamp(along.x,0.,span),along.y));
            float alpha=clamp(width*.5+.5-distanceToLine,0.,1.);
            if(alpha<=0.)discard;
            vec3 c=max(tint*albedo,vec3(0.));
            if(encode)c=mix(12.92*c,1.055*pow(c,vec3(1./2.4))-.055,step(.0031308,c));
            result=vec4(c,alpha*opacity);
        }
        """;

    private ShaderProgram? _wide;
    private readonly Matrix4 _mvp = new();
    private readonly Dictionary<LineSegmentsGeometry, (int Revision, InstanceBatch Batch)> _segments = [];

    private void DrawSegments(LineSegments2 line)
    {
        var geometry = line.Geometry;
        if (geometry.InstanceCount == 0) return;
        if (!_segments.TryGetValue(geometry, out var entry) || entry.Revision != geometry.Revision)
        {
            entry.Batch?.Dispose();
            entry = (geometry.Revision, new InstanceBatch(geometry,
                "instanceStart", "instanceEnd", "instanceColorStart", "instanceColorEnd"));
            _segments[geometry] = entry;
        }
        var material = line.Material;
        Configure(material);
        GL.Disable(EnableCap.CullFace);
        var program = _wide ??= new(_wideVertex, _wideFragment);
        program.Use();
        _mvp.MultiplyMatrices(_vp, line.MatrixWorld).ToArray(_matrix);
        GL.UniformMatrix4(program.Location("mvp"), 1, false, _matrix);
        GL.Uniform2(program.Location("resolution"), (float)_viewport[2], (float)_viewport[3]);
        GL.Uniform1(program.Location("width"), (float)(material.Linewidth * _pixelRatio));
        GL.Uniform1(program.Location("useColors"), material.VertexColors ? 1 : 0);
        GL.Uniform1(program.Location("opacity"), (float)material.Opacity);
        GL.Uniform1(program.Location("encode"), OutputColorSpace == ColorSpace.Srgb ? 1 : 0);
        var c = material.Color;
        GL.Uniform3(program.Location("albedo"), (float)c.R, (float)c.G, (float)c.B);
        entry.Batch.Draw();
    }
}
