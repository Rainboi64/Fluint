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
