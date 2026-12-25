// The page's half of Fluint.Windowing.Browser: the canvas as a window, and the frames.

const canvas = document.getElementById('canvas');
let request = 0;

export const pageWindow = {
    width: () => canvas.clientWidth,
    height: () => canvas.clientHeight,
    scale: () => window.devicePixelRatio || 1,
    screenWidth: () => window.screen.width,
    screenHeight: () => window.screen.height,
    title: text => { document.title = text; },
    resize: (width, height) => { canvas.width = width; canvas.height = height; },
    start: frame => {
        const next = time => {
            request = requestAnimationFrame(next);
            try {
                frame(time);
            } catch (error) {
                cancelAnimationFrame(request);
                document.getElementById('note').textContent = String(error);
                throw error;
            }
        };
        request = requestAnimationFrame(next);
    },
    stop: () => cancelAnimationFrame(request)
};
