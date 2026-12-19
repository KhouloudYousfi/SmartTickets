import { useEffect, useRef } from 'react';

export function GridCanvas() {
  const ref = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const canvas = ref.current;
    if (!canvas) return;
    const gl = canvas.getContext('webgl');
    if (!gl) return;

    let mouseX = -1000, mouseY = -1000;
    const onMove = (e: MouseEvent) => { mouseX = e.clientX; mouseY = gl.canvas.height - e.clientY; };
    const motionPreference = window.matchMedia('(prefers-reduced-motion: reduce)');

    const VERT = `attribute vec2 position; void main(){gl_Position=vec4(position,0.0,1.0);}`;
    const FRAG = `
precision highp float;
uniform float u_time;
uniform float u_light;
uniform vec2 u_resolution;
uniform vec2 u_mouse;

// ITANIS Brand Colors
const vec3 colorPrimary = vec3(0.941, 0.353, 0.157); // #F05A28
const vec3 colorSecondary = vec3(1.0, 0.416, 0.173); // #FF6A2C
const vec3 colorBlack = vec3(0.039, 0.039, 0.039);   // #0A0A0A
const vec3 colorWarm = vec3(0.973, 0.957, 0.929);    // #F8F4ED
const vec3 colorGridDark = vec3(0.20, 0.20, 0.20);
const vec3 colorGridLight = vec3(0.68, 0.63, 0.57);

void main() {
    vec2 uv = gl_FragCoord.xy / u_resolution.xy;
    vec2 center = uv - 0.5;
    center.x *= u_resolution.x / u_resolution.y;

    // Layer 0: Background
    vec3 color = mix(colorBlack, colorWarm, u_light);

    // Layer 1: Tactical Grid
    float gridSize = 60.0;
    vec2 gridUv = fract(gl_FragCoord.xy / gridSize);
    float gridLine = 1.0 - smoothstep(0.0, 0.03, length(gridUv - 0.5));
    vec3 gridColor = mix(colorGridDark, colorGridLight, u_light);
    color = mix(color, gridColor, gridLine * mix(0.28, 0.16, u_light));

    // Pulsing intersections
    float pulse = 0.1 + 0.15 * (0.5 + 0.5 * sin(u_time * 2.0));
    color += colorPrimary * gridLine * pulse * mix(0.08, 0.035, u_light);

    // Layer 2: Data Flow Lines (Diagonal)
    float lineUv = uv.x + uv.y;
    float flow = 0.0;
    for(float i = 0.0; i < 5.0; i++) {
        float speed = 0.05 + i * 0.02;
        float width = 0.0015;
        float pos = fract(u_time * speed + i * 0.4);
        flow += 1.0 - smoothstep(0.0, width, abs(lineUv - pos * 2.0));
    }
    vec3 flowColor = mix(colorPrimary, vec3(0.78, 0.46, 0.33), u_light);
    color = mix(color, flowColor, min(flow, 1.0) * mix(0.14, 0.11, u_light));

    // Layer 3: Mouse Interaction (Subtle Halo)
    vec2 mouse = u_mouse / u_resolution;
    vec2 mouseCenter = uv - mouse;
    mouseCenter.x *= u_resolution.x / u_resolution.y;
    float mouseDist = length(mouseCenter);
    float mouseHalo = 1.0 - smoothstep(0.0, mix(0.32, 0.40, u_light), mouseDist);
    color = mix(color, colorSecondary, mouseHalo * mix(0.08, 0.12, u_light));

    // Layer 4: Vignette
    float vignette = 1.0 - smoothstep(0.3, 1.2, length(center));
    color *= mix(mix(0.6, 1.0, vignette), mix(0.94, 1.0, vignette), u_light);

    gl_FragColor = vec4(color, 1.0);
}
    `;

    const mkShader = (t: number, s: string) => {
        const sh=gl.createShader(t)!;
        gl.shaderSource(sh,s);
        gl.compileShader(sh);
        if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) {
            console.error('WebGL Shader Compilation Error:', gl.getShaderInfoLog(sh));
        }
        return sh;
    };
    const prog = gl.createProgram()!;
    gl.attachShader(prog, mkShader(gl.VERTEX_SHADER, VERT));
    gl.attachShader(prog, mkShader(gl.FRAGMENT_SHADER, FRAG));
    gl.linkProgram(prog); gl.useProgram(prog);

    const buf = gl.createBuffer()!;
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1,1,-1,-1,1,-1,1,1,-1,1,1]), gl.STATIC_DRAW);
    const loc = gl.getAttribLocation(prog, 'position');
    gl.enableVertexAttribArray(loc); gl.vertexAttribPointer(loc, 2, gl.FLOAT, false, 0, 0);

    const uT=gl.getUniformLocation(prog,'u_time');
    const uLight=gl.getUniformLocation(prog,'u_light');
    const uR=gl.getUniformLocation(prog,'u_resolution');
    const uM=gl.getUniformLocation(prog,'u_mouse');

    let raf: number | undefined;
    let lastFrameTime = 0;
    let lightAmount = document.documentElement.dataset.theme === 'light' ? 1 : 0;
    const draw = (t: number) => {
      const dw=canvas.clientWidth, dh=canvas.clientHeight;
      if(canvas.width!==dw||canvas.height!==dh){canvas.width=dw;canvas.height=dh;}
      gl.viewport(0,0,canvas.width,canvas.height);
      gl.uniform1f(uT,motionPreference.matches ? 0 : t*0.001);
      gl.uniform1f(uLight,lightAmount);
      gl.uniform2f(uR,canvas.width,canvas.height); gl.uniform2f(uM,mouseX,mouseY);
      gl.drawArrays(gl.TRIANGLES,0,6);
    };

    const render = (time: number) => {
      raf = undefined;
      if (document.visibilityState === 'hidden') return;
      if (!motionPreference.matches && time - lastFrameTime < 1000 / 30) {
        raf = requestAnimationFrame(render);
        return;
      }

      lastFrameTime = time;
      draw(time);
      if (!motionPreference.matches) raf = requestAnimationFrame(render);
    };
    const stop = () => {
      if (raf !== undefined) cancelAnimationFrame(raf);
      raf = undefined;
    };
    const start = () => {
      if (document.visibilityState === 'hidden' || raf !== undefined) return;
      if (motionPreference.matches) draw(0);
      else raf = requestAnimationFrame(render);
    };
    const onVisibilityChange = () => {
      if (document.visibilityState === 'hidden') {
        stop();
        return;
      }
      lastFrameTime = 0;
      start();
    };
    const onThemeChange = () => {
      lightAmount = document.documentElement.dataset.theme === 'light' ? 1 : 0;
      if (motionPreference.matches) draw(0);
    };
    const onMotionPreferenceChange = () => {
      stop();
      lastFrameTime = 0;
      if (motionPreference.matches) window.removeEventListener('mousemove', onMove);
      else window.addEventListener('mousemove', onMove);
      start();
    };

    if (!motionPreference.matches) window.addEventListener('mousemove', onMove);
    const themeObserver = new MutationObserver(onThemeChange);
    themeObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    motionPreference.addEventListener('change', onMotionPreferenceChange);
    document.addEventListener('visibilitychange', onVisibilityChange);
    start();

    return () => {
      stop();
      window.removeEventListener('mousemove', onMove);
      themeObserver.disconnect();
      motionPreference.removeEventListener('change', onMotionPreferenceChange);
      document.removeEventListener('visibilitychange', onVisibilityChange);
    };
  }, []);

  return (
    <canvas
        id="grid-canvas"
        ref={ref}
        style={{ position: 'fixed', top: 0, left: 0, width: '100vw', height: '100vh', zIndex: 0, pointerEvents: 'none' }}
    />
  );
}
