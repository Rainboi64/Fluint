import { dotnet } from './_framework/dotnet.js';
import { pageWindow } from './window.js';

const note = document.getElementById('note');
try {
    const runtime = await dotnet.withApplicationArguments(...new URLSearchParams(location.search).getAll('arg')).create();
    runtime.setModuleImports('fluint.window', pageWindow);
    runtime.setModuleImports('fluint.page', {
        address: () => document.baseURI,
        look: () => new URLSearchParams(location.search).get('look') ?? '',
        firstPicture: () => {
            note.remove();
            window.fluintFirstPicture = performance.now();
            console.log(`Fluint: first picture after ${window.fluintFirstPicture.toFixed(0)} ms`);
        }
    });
    await runtime.runMain();
} catch (error) {
    note.textContent = String(error);
    throw error;
}
