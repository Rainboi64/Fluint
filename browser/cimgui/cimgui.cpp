// Dear ImGui and its C functions for a page, as one file: NativeFileReference names the library after it, and C# asks for "cimgui".
// Everything in "source" is unchanged: see README.md there for where it comes from.

// ImGui.NET keeps an image in an IntPtr, which has 32 bits in a page. Without this it would be a number with 64 bits.
#define ImTextureID void*

// Nobody opens it, and it is a third of the whole library.
#define IMGUI_DEFINE_MATH_OPERATORS
#define IMGUI_DISABLE_DEMO_WINDOWS

// The library of the desktop has no such checks at all. Here one would end the page without a word, so it only says what is wrong, once for each place.
#include <emscripten/console.h>
#define IM_ASSERT(condition) do { static bool said; if (!(condition) && !said) { said = true; emscripten_console_error("ImGui: not so: " #condition); } } while (0)

#include "source/cimgui.cpp"
#include "source/imgui/imgui.cpp"
#include "source/imgui/imgui_demo.cpp"
#include "source/imgui/imgui_draw.cpp"
#include "source/imgui/imgui_tables.cpp"
#include "source/imgui/imgui_widgets.cpp"

// ImGui.NET declares it, and in a page every declared function has to be there. Fluint does not use this other way to draw letters.
CIMGUI_API const ImFontBuilderIO* ImGuiFreeType_GetBuilderForFreeType() { return nullptr; }
