// The two things that .NET cannot do itself: make a context for the canvas, and find a function of OpenGL by its name.
// Emscripten, the compiler behind .NET for pages, brings an OpenGL ES 3.0 that is written on top of WebGL2.

#include <emscripten/html5.h>
#include <emscripten/html5_webgl.h>

int fluint_webgl_create(const char *canvas)
{
    EmscriptenWebGLContextAttributes wanted;
    emscripten_webgl_init_context_attributes(&wanted);
    wanted.majorVersion = 2;
    wanted.alpha = 0;
    wanted.depth = 1;
    wanted.stencil = 1;
    wanted.antialias = 0;
    wanted.powerPreference = EM_WEBGL_POWER_PREFERENCE_HIGH_PERFORMANCE;
    wanted.enableExtensionsByDefault = 1;
    EMSCRIPTEN_WEBGL_CONTEXT_HANDLE context = emscripten_webgl_create_context(canvas, &wanted);
    return context <= 0 ? 0 : emscripten_webgl_make_context_current(context) == EMSCRIPTEN_RESULT_SUCCESS;
}

void *fluint_webgl_find(const char *name)
{
    return emscripten_webgl_get_proc_address(name);
}

// Never called: see WebGLShapes.cs. A linked program has to have what it declares.
int fluint_webgl_shape_0(void) { return 0; }
int fluint_webgl_shape_1(int a) { return 0; }
int fluint_webgl_shape_2(int a, int b) { return 0; }
void fluint_webgl_shape_3(double a) { }
void fluint_webgl_shape_4(float a) { }
void fluint_webgl_shape_5(int a) { }
void fluint_webgl_shape_6(float a, float b) { }
void fluint_webgl_shape_7(int a, int b) { }
void fluint_webgl_shape_8(int a, int b, float c) { }
void fluint_webgl_shape_9(int a, int b, int c) { }
void fluint_webgl_shape_10(float a, float b, float c, float d) { }
void fluint_webgl_shape_11(int a, int b, int c, int d) { }
void fluint_webgl_shape_12(int a, int b, int c, int d, int e) { }
void fluint_webgl_shape_13(int a, int b, int c, int d, int e, int f) { }
void fluint_webgl_shape_14(int a, int b, int c, int d, int e, int f, int g) { }
void fluint_webgl_shape_15(int a, int b, int c, int d, int e, int f, int g, int h, int i) { }
void fluint_webgl_shape_16(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j) { }
