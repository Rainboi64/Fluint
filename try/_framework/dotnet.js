//! Licensed to the .NET Foundation under one or more agreements.
//! The .NET Foundation licenses this file to you under the MIT license.

const e=()=>(async()=>{try{return new WebAssembly.Module(Uint8Array.from(atob("AGFzbQEAAAABBAFgAAADAgEAChABDgACaR9AAQMAAAsACxoL"),e=>e.codePointAt(0))),!0}catch(e){return!1}})(),o=async()=>WebAssembly.validate(new Uint8Array([0,97,115,109,1,0,0,0,1,5,1,96,0,1,123,3,2,1,0,10,15,1,13,0,65,1,253,15,65,2,253,15,253,128,2,11])),t=async()=>WebAssembly.validate(new Uint8Array([0,97,115,109,1,0,0,0,1,5,1,96,0,1,123,3,2,1,0,10,10,1,8,0,65,0,253,15,253,98,11])),n=Symbol.for("wasm promise_control");function r(e,o){let t=null;const r=new Promise(function(n,r){t={isDone:!1,promise:null,resolve:o=>{t.isDone||(t.isDone=!0,n(o),e&&e())},reject:e=>{t.isDone||(t.isDone=!0,r(e),o&&o())}}});t.promise=r;const s=r;return s[n]=t,{promise:s,promise_control:t}}function s(e){return e[n]}function i(e){e&&function(e){return void 0!==e[n]}(e)||We(!1,"Promise is not controllable")}const a="__mono_message__",l=["debug","log","trace","warn","info","error"],c="MONO_WASM: ";let d,u,f,m,g,p;function h(e){m=e}function b(e){if(ke.diagnosticTracing){const o="function"==typeof e?e():e;console.debug(c+o)}}function w(e,...o){console.info(c+e,...o)}function y(e,...o){console.info(e,...o)}function v(e,...o){console.warn(c+e,...o)}function _(e,...o){if(o&&o.length>0&&o[0]&&"object"==typeof o[0]){if(o[0].silent)return;if(o[0].toString)return void console.error(c+e,o[0].toString())}console.error(c+e,...o)}function A(e,o,t){return function(...n){try{let r=n[0];if(void 0===r)r="undefined";else if(null===r)r="null";else if("function"==typeof r)r=r.toString();else if("string"!=typeof r)try{r=JSON.stringify(r)}catch(e){r=r.toString()}o(t?JSON.stringify({method:e,payload:r,arguments:n.slice(1)}):[e+r,...n.slice(1)])}catch(e){f.error(`proxyConsole failed: ${e}`)}}}function x(e,o,t){u=o,m=e,f={...o};const n=`${t}/console`.replace("https://","wss://").replace("http://","ws://");d=new WebSocket(n),d.addEventListener("error",R),d.addEventListener("close",j),function(){for(const e of l)u[e]=A(`console.${e}`,E,!0)}()}function T(e){let o=30;const t=()=>{d?0==d.bufferedAmount||0==o?(e&&y(e),function(){for(const e of l)u[e]=A(`console.${e}`,f.log,!1)}(),d.removeEventListener("error",R),d.removeEventListener("close",j),d.close(1e3,e),d=void 0):(o--,globalThis.setTimeout(t,100)):e&&f&&f.log(e)};t()}function E(e){d&&d.readyState===WebSocket.OPEN?d.send(e):f.log(e)}function R(e){f.error(`[${m}] proxy console websocket error: ${e}`,e)}function j(e){f.debug(`[${m}] proxy console websocket closed: ${e}`,e)}function D(){ke.preferredIcuAsset=C(ke.config);let e="invariant"==ke.config.globalizationMode;if(!e)if(ke.preferredIcuAsset)ke.diagnosticTracing&&b("ICU data archive(s) available, disabling invariant mode");else{if("custom"===ke.config.globalizationMode||"all"===ke.config.globalizationMode||"sharded"===ke.config.globalizationMode){const e="invariant globalization mode is inactive and no ICU data archives are available";throw _(`ERROR: ${e}`),new Error(e)}ke.diagnosticTracing&&b("ICU data archive(s) not available, using invariant globalization mode"),e=!0,ke.preferredIcuAsset=null}const o="DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",t=ke.config.environmentVariables;if(void 0===t[o]&&e&&(t[o]="1"),void 0===t.TZ)try{const e=Intl.DateTimeFormat().resolvedOptions().timeZone||null;e&&(t.TZ=e)}catch(e){w("failed to detect timezone, will fallback to UTC")}}function C(e){var o;if((null===(o=e.resources)||void 0===o?void 0:o.icu)&&"invariant"!=e.globalizationMode){const o=e.applicationCulture||(Me?globalThis.navigator&&globalThis.navigator.languages&&globalThis.navigator.languages[0]:Intl.DateTimeFormat().resolvedOptions().locale);e.applicationCulture||(e.applicationCulture=o);const t=e.resources.icu;let n=null;if("custom"===e.globalizationMode){if(t.length>=1)return t[0].name}else o&&"all"!==e.globalizationMode?"sharded"===e.globalizationMode&&(n=function(e){const o=e.split("-")[0];return"en"===o||["fr","fr-FR","it","it-IT","de","de-DE","es","es-ES"].includes(e)?"icudt_EFIGS.dat":["zh","ko","ja"].includes(o)?"icudt_CJK.dat":"icudt_no_CJK.dat"}(o)):n="icudt.dat";if(n)for(let e=0;e<t.length;e++){const o=t[e];if(o.virtualPath===n)return o.name}}return e.globalizationMode="invariant",null}(new Date).valueOf();const M=class{constructor(e){this.url=e}toString(){return this.url}};async function S(e){if(Se&&"function"!=typeof globalThis.atob){const e="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";globalThis.atob=o=>{const t=String(o).replace(/=+$/,"");let n="";for(let o=0,r=0,s=0;s<t.length;s++){const i=e.indexOf(t.charAt(s));-1!==i&&(r=o%4?64*r+i:i,o++%4&&(n+=String.fromCharCode(255&r>>(-2*o&6))))}return n}}if(Re){const e=await import(/*! webpackIgnore: true */"process"),o=14;if(e.versions.node.split(".")[0]<o)throw new Error(`NodeJS at '${e.execPath}' has too low version '${e.versions.node}', please use at least ${o}.`)}const o=/*! webpackIgnore: true */import.meta.url,t=o.indexOf("?");var n;if(t>0&&(ke.modulesUniqueQuery=o.substring(t)),ke.scriptUrl=o.replace(/\\/g,"/").replace(/[?#].*/,""),ke.scriptDirectory=(n=ke.scriptUrl).slice(0,n.lastIndexOf("/"))+"/",ke.locateFile=e=>"URL"in globalThis&&globalThis.URL!==M?new URL(e,ke.scriptDirectory).toString():I(e)?e:ke.scriptDirectory+e,ke.fetch_like=U,ke.out=console.log,ke.err=console.error,ke.onDownloadResourceProgress=e.onDownloadResourceProgress,Me&&globalThis.navigator){const e=globalThis.navigator,o=e.userAgentData&&e.userAgentData.brands;o&&o.length>0?ke.isChromium=o.some(e=>"Google Chrome"===e.brand||"Microsoft Edge"===e.brand||"Chromium"===e.brand):e.userAgent&&(ke.isChromium=e.userAgent.includes("Chrome"),ke.isFirefox=e.userAgent.includes("Firefox"))}void 0===globalThis.URL&&(globalThis.URL=M)}async function U(e,o){try{const t="function"==typeof globalThis.fetch;if(Re){const n=e.startsWith("file://");if(!n&&t)return globalThis.fetch(e,o||{credentials:"same-origin"});g||(p=await import(/*! webpackIgnore: true */"url"),g=await import(/*! webpackIgnore: true */"fs")),n&&(e=p.fileURLToPath(e));const r=await g.promises.readFile(e);return{ok:!0,headers:{length:0,get:()=>null},url:e,arrayBuffer:()=>r,json:()=>JSON.parse(r),text:()=>{throw new Error("NotImplementedException")}}}if(t)return globalThis.fetch(e,o||{credentials:"same-origin"});if("function"==typeof read)return{ok:!0,url:e,headers:{length:0,get:()=>null},arrayBuffer:()=>new Uint8Array(read(e,"binary")),json:()=>JSON.parse(read(e,"utf8")),text:()=>read(e,"utf8")}}catch(o){return{ok:!1,url:e,status:500,headers:{length:0,get:()=>null},statusText:"ERR28: "+o,arrayBuffer:()=>{throw o},json:()=>{throw o},text:()=>{throw o}}}throw new Error("No fetch implementation available")}const P=/^[a-zA-Z][a-zA-Z\d+\-.]*?:\/\//,k=/[a-zA-Z]:[\\/]/;function I(e){return Re||Se?e.startsWith("/")||e.startsWith("\\")||-1!==e.indexOf("///")||k.test(e):P.test(e)}let O,$=0;const L=[],N=[],z=new Map,F={"js-module-runtime":!0,"js-module-dotnet":!0,"js-module-native":!0,"js-module-diagnostics":!0},W={...F,"js-module-library-initializer":!0},V={...F,dotnetwasm:!0,heap:!0,manifest:!0},B={...W,manifest:!0},J={...W,dotnetwasm:!0},H={dotnetwasm:!0,symbols:!0},Q={...W,dotnetwasm:!0,symbols:!0},q={symbols:!0};function G(e){return!("icu"==e.behavior&&e.name!=ke.preferredIcuAsset)}function Z(e,o,t){null!=o||(o=[]),We(1==o.length,`Expect to have one ${t} asset in resources`);const n=o[0];return n.behavior=t,K(n),e.push(n),n}function K(e){V[e.behavior]&&z.set(e.behavior,e)}function X(e){We(V[e],`Unknown single asset behavior ${e}`);const o=z.get(e);if(o&&!o.resolvedUrl)if(o.resolvedUrl=ke.locateFile(o.name),F[o.behavior]){const e=me(o);e?("string"!=typeof e&&We(!1,"loadBootResource response for 'dotnetjs' type should be a URL string"),o.resolvedUrl=e):o.resolvedUrl=le(o.resolvedUrl,o.behavior)}else if("dotnetwasm"!==o.behavior)throw new Error(`Unknown single asset behavior ${e}`);return o}function Y(e){const o=X(e);return We(o,`Single asset for ${e} not found`),o}let ee=!1;async function oe(){if(!ee){ee=!0,ke.diagnosticTracing&&b("mono_download_assets");try{const e=[],o=[],t=(e,o)=>{!Q[e.behavior]&&G(e)&&ke.expected_instantiated_assets_count++,!J[e.behavior]&&G(e)&&(ke.expected_downloaded_assets_count++,o.push(se(e)))};for(const o of L)t(o,e);for(const e of N)t(e,o);ke.allDownloadsQueued.promise_control.resolve(),Promise.all([...e,...o]).then(()=>{ke.allDownloadsFinished.promise_control.resolve()}).catch(e=>{throw ke.err("Error in mono_download_assets: "+e),Xe(1,e),e}),await ke.runtimeModuleLoaded.promise;const n=async e=>{const o=await e;if(H[o.behavior])return"symbols"===o.behavior&&(await Pe.instantiate_symbols_asset(o),ge(o)),void++ke.actual_downloaded_assets_count;if(o.buffer){if(!Q[o.behavior]){o.buffer&&"object"==typeof o.buffer||We(!1,"asset buffer must be array-like or buffer-like or promise of these"),"string"!=typeof o.resolvedUrl&&We(!1,"resolvedUrl must be string");const e=o.resolvedUrl,t=await o.buffer,n=new Uint8Array(t);ge(o),await Pe.beforeOnRuntimeInitialized.promise,await Pe.afterInstantiateWasm.promise,Pe.instantiate_asset(o,e,n)}}else o.isOptional||We(!1,"Expected asset to have the downloaded buffer"),!J[o.behavior]&&G(o)&&ke.expected_downloaded_assets_count--,!Q[o.behavior]&&G(o)&&ke.expected_instantiated_assets_count--},r=[],s=[];for(const o of e)r.push(n(o));for(const e of o)s.push(n(e));Promise.all(r).then(()=>{Ce||Pe.coreAssetsInMemory.promise_control.resolve()}).catch(e=>{throw ke.err("Error in mono_download_assets: "+e),Xe(1,e),e}),Promise.all(s).then(async()=>{Ce||(await Pe.coreAssetsInMemory.promise,Pe.allAssetsInMemory.promise_control.resolve())}).catch(e=>{throw ke.err("Error in mono_download_assets: "+e),Xe(1,e),e})}catch(e){throw ke.err("Error in mono_download_assets: "+e),e}}}let te=!1;function ne(){if(te)return;te=!0;const e=ke.config,o=[];if(e.assets)for(const o of e.assets)"object"!=typeof o&&We(!1,`asset must be object, it was ${typeof o} : ${o}`),"string"!=typeof o.behavior&&We(!1,"asset behavior must be known string"),"string"!=typeof o.name&&We(!1,"asset name must be string"),o.resolvedUrl&&"string"!=typeof o.resolvedUrl&&We(!1,"asset resolvedUrl could be string"),o.hash&&"string"!=typeof o.hash&&We(!1,"asset resolvedUrl could be string"),o.pendingDownload&&"object"!=typeof o.pendingDownload&&We(!1,"asset pendingDownload could be object"),o.isCore?L.push(o):N.push(o),K(o);else if(e.resources){const t=e.resources;t.wasmNative||We(!1,"resources.wasmNative must be defined"),t.jsModuleNative||We(!1,"resources.jsModuleNative must be defined"),t.jsModuleRuntime||We(!1,"resources.jsModuleRuntime must be defined"),Z(N,t.wasmNative,"dotnetwasm"),Z(o,t.jsModuleNative,"js-module-native"),Z(o,t.jsModuleRuntime,"js-module-runtime"),t.jsModuleDiagnostics&&Z(o,t.jsModuleDiagnostics,"js-module-diagnostics");const n=(e,o,t)=>{const n=e;n.behavior=o,t?(n.isCore=!0,L.push(n)):N.push(n)};if(t.coreAssembly)for(let e=0;e<t.coreAssembly.length;e++)n(t.coreAssembly[e],"assembly",!0);if(t.assembly)for(let e=0;e<t.assembly.length;e++)n(t.assembly[e],"assembly",!t.coreAssembly);if(0!=e.debugLevel&&ke.isDebuggingSupported()){if(t.corePdb)for(let e=0;e<t.corePdb.length;e++)n(t.corePdb[e],"pdb",!0);if(t.pdb)for(let e=0;e<t.pdb.length;e++)n(t.pdb[e],"pdb",!t.corePdb)}if(e.loadAllSatelliteResources&&t.satelliteResources)for(const e in t.satelliteResources)for(let o=0;o<t.satelliteResources[e].length;o++){const r=t.satelliteResources[e][o];r.culture=e,n(r,"resource",!t.coreAssembly)}if(t.coreVfs)for(let e=0;e<t.coreVfs.length;e++)n(t.coreVfs[e],"vfs",!0);if(t.vfs)for(let e=0;e<t.vfs.length;e++)n(t.vfs[e],"vfs",!t.coreVfs);const r=C(e);if(r&&t.icu)for(let e=0;e<t.icu.length;e++){const o=t.icu[e];o.name===r&&n(o,"icu",!1)}if(t.wasmSymbols)for(let e=0;e<t.wasmSymbols.length;e++)n(t.wasmSymbols[e],"symbols",!1)}if(e.appsettings)for(let o=0;o<e.appsettings.length;o++){const t=e.appsettings[o],n=pe(t);"appsettings.json"!==n&&n!==`appsettings.${e.applicationEnvironment}.json`||N.push({name:t,behavior:"vfs",cache:"no-cache",useCredentials:!0})}e.assets=[...L,...N,...o]}async function re(e){const o=await se(e);return await o.pendingDownloadInternal.response,o.buffer}async function se(e){try{return await ie(e)}catch(o){if(!ke.enableDownloadRetry)throw o;if(Se||Re)throw o;if(e.pendingDownload&&e.pendingDownloadInternal==e.pendingDownload)throw o;if(e.resolvedUrl&&-1!=e.resolvedUrl.indexOf("file://"))throw o;const t="force-cache"===e.cache;if(o&&404==o.status&&!t)throw o;t&&(e.cache="reload"),e.pendingDownloadInternal=void 0,await ke.allDownloadsQueued.promise;try{return ke.diagnosticTracing&&b(`Retrying download '${e.name}'`),await ie(e)}catch(o){if(t&&o instanceof Error&&"status"in o&&404===o.status)throw o;return e.pendingDownloadInternal=void 0,await new Promise(e=>globalThis.setTimeout(e,100)),ke.diagnosticTracing&&b(`Retrying download (2) '${e.name}' after delay`),await ie(e)}}}async function ie(e){for(;O;)await O.promise;try{++$,$==ke.maxParallelDownloads&&(ke.diagnosticTracing&&b("Throttling further parallel downloads"),O=r());const o=await async function(e){if(e.pendingDownload&&(e.pendingDownloadInternal=e.pendingDownload),e.pendingDownloadInternal&&e.pendingDownloadInternal.response)return e.pendingDownloadInternal.response;if(e.buffer){const o=await e.buffer;return e.resolvedUrl||(e.resolvedUrl="undefined://"+e.name),e.pendingDownloadInternal={url:e.resolvedUrl,name:e.name,response:Promise.resolve({ok:!0,arrayBuffer:()=>o,json:()=>JSON.parse(new TextDecoder("utf-8").decode(o)),text:()=>new TextDecoder("utf-8").decode(o),headers:{get:()=>{}}})},e.pendingDownloadInternal.response}const o=e.loadRemote&&ke.config.remoteSources?ke.config.remoteSources:[""];let t;for(let n of o){n=n.trim(),"./"===n&&(n="");const o=ae(e,n);e.name===o?ke.diagnosticTracing&&b(`Attempting to download '${o}'`):ke.diagnosticTracing&&b(`Attempting to download '${o}' for ${e.name}`);try{e.resolvedUrl=o;const n=ue(e);if(e.pendingDownloadInternal=n,t=await n.response,!t||!t.ok)continue;return t}catch(e){t||(t={ok:!1,url:o,status:0,statusText:""+e});continue}}const n=e.isOptional||e.name.match(/\.pdb$/)&&ke.config.ignorePdbLoadErrors;if(t||We(!1,`Response undefined ${e.name}`),!n){const o=new Error(`download '${t.url}' for ${e.name} failed ${t.status} ${t.statusText}`);throw o.status=t.status,o}w(`optional download '${t.url}' for ${e.name} failed ${t.status} ${t.statusText}`)}(e);if(!o)return e;const t=("force-cache"===e.cache||"reload"===e.cache)&&"vfs"!==e.behavior&&"symbols"!==e.behavior;if(t&&"0"===o.headers.get("Content-Length"))throw new Error(`Failed to load resource '${e.name}': empty response`);if(H[e.behavior])return e;const n=await o.arrayBuffer();if(t&&0===n.byteLength)throw new Error(`Failed to load resource '${e.name}': empty response`);return e.buffer=n,++ke.actual_downloaded_assets_count,e}finally{if(--$,O&&$==ke.maxParallelDownloads-1){ke.diagnosticTracing&&b("Resuming more parallel downloads");const e=O;O=void 0,e.promise_control.resolve()}}}function ae(e,o){let t;return null==o&&We(!1,`sourcePrefix must be provided for ${e.name}`),e.resolvedUrl?t=e.resolvedUrl:(t=""===o?"assembly"===e.behavior||"pdb"===e.behavior?e.name:"resource"===e.behavior&&e.culture&&""!==e.culture?`${e.culture}/${e.name}`:e.name:o+e.name,t=le(ke.locateFile(t),e.behavior)),t&&"string"==typeof t||We(!1,"attemptUrl need to be path or url string"),t}function le(e,o){return ke.modulesUniqueQuery&&B[o]&&(e+=ke.modulesUniqueQuery),e}const ce=new Set,de=new Set;function ue(e){try{e.resolvedUrl||We(!1,"Request's resolvedUrl must be set");const o=function(e){let o=e.resolvedUrl;if(ke.loadBootResource){const t=me(e);if(t instanceof Promise)return t;"string"==typeof t&&(o=t)}const t={};return e.cache?t.cache=e.cache:ke.config.disableNoCacheFetch||(t.cache="no-cache"),e.useCredentials?t.credentials="include":!ke.config.disableIntegrityCheck&&e.hash&&(t.integrity=e.hash),ke.fetch_like(o,t)}(e),t={name:e.name,url:e.resolvedUrl,response:o};return de.add(e.name),t.response=t.response.then(o=>{var t;return ce.has(e.name)||("assembly"==e.behavior&&ke.loadedAssemblies.push(e.name),null===(t=ke.onDownloadResourceProgress)||void 0===t||t.call(ke,ce.size+1,de.size),ce.add(e.name)),o}),t}catch(o){const t={ok:!1,url:e.resolvedUrl,status:500,statusText:"ERR29: "+o,arrayBuffer:()=>{throw o},json:()=>{throw o}};return{name:e.name,url:e.resolvedUrl,response:Promise.resolve(t)}}}const fe={resource:"assembly",assembly:"assembly",pdb:"pdb",icu:"globalization",vfs:"configuration",manifest:"manifest",dotnetwasm:"dotnetwasm","js-module-dotnet":"dotnetjs","js-module-native":"dotnetjs","js-module-runtime":"dotnetjs"};function me(e){var o;if(ke.loadBootResource){const t=null!==(o=e.hash)&&void 0!==o?o:"",n=e.resolvedUrl,r=fe[e.behavior];if(r){const o=ke.loadBootResource(r,e.name,n,t,e.behavior);return"string"==typeof o?function(e){return"string"!=typeof e&&We(!1,"url must be a string"),!I(e)&&0!==e.indexOf("./")&&0!==e.indexOf("../")&&globalThis.URL&&globalThis.document&&globalThis.document.baseURI&&(e=new URL(e,globalThis.document.baseURI).toString()),e}(o):o}}}function ge(e){e.pendingDownloadInternal=null,e.pendingDownload=null,e.buffer=null,e.moduleExports=null}function pe(e){let o=e.lastIndexOf("/");return o>=0&&o++,e.substring(o)}async function he(e){e&&await Promise.all((null!=e?e:[]).map(e=>async function(e){try{const o=e.name;if(!e.moduleExports){const t=le(ke.locateFile(o),"js-module-library-initializer");ke.diagnosticTracing&&b(`Attempting to import '${t}' for ${e}`),e.moduleExports=await import(/*! webpackIgnore: true */t)}ke.libraryInitializers.push({scriptName:o,exports:e.moduleExports})}catch(o){v(`Failed to import library initializer '${e}': ${o}`)}}(e)))}async function be(e,o){if(!ke.libraryInitializers)return;const t=[];for(let n=0;n<ke.libraryInitializers.length;n++){const r=ke.libraryInitializers[n];r.exports[e]&&t.push(we(r.scriptName,e,()=>r.exports[e](...o)))}await Promise.all(t)}async function we(e,o,t){try{await t()}catch(t){throw v(`Failed to invoke '${o}' on library initializer '${e}': ${t}`),Xe(1,t),t}}function ye(e,o){if(e===o)return e;const t={...o};return void 0!==t.assets&&t.assets!==e.assets&&(t.assets=[...e.assets||[],...t.assets||[]]),void 0!==t.resources&&(t.resources=_e(e.resources||{assembly:[],jsModuleNative:[],jsModuleRuntime:[],wasmNative:[]},t.resources)),void 0!==t.environmentVariables&&(t.environmentVariables={...e.environmentVariables||{},...t.environmentVariables||{}}),void 0!==t.runtimeOptions&&t.runtimeOptions!==e.runtimeOptions&&(t.runtimeOptions=[...e.runtimeOptions||[],...t.runtimeOptions||[]]),Object.assign(e,t)}function ve(e,o){if(e===o)return e;const t={...o};return t.config&&(e.config||(e.config={}),t.config=ye(e.config,t.config)),Object.assign(e,t)}function _e(e,o){if(e===o)return e;const t={...o};return void 0!==t.coreAssembly&&(t.coreAssembly=[...e.coreAssembly||[],...t.coreAssembly||[]]),void 0!==t.assembly&&(t.assembly=[...e.assembly||[],...t.assembly||[]]),void 0!==t.lazyAssembly&&(t.lazyAssembly=[...e.lazyAssembly||[],...t.lazyAssembly||[]]),void 0!==t.corePdb&&(t.corePdb=[...e.corePdb||[],...t.corePdb||[]]),void 0!==t.pdb&&(t.pdb=[...e.pdb||[],...t.pdb||[]]),void 0!==t.jsModuleNative&&(t.jsModuleNative=[...e.jsModuleNative||[],...t.jsModuleNative||[]]),void 0!==t.jsModuleDiagnostics&&(t.jsModuleDiagnostics=[...e.jsModuleDiagnostics||[],...t.jsModuleDiagnostics||[]]),void 0!==t.jsModuleRuntime&&(t.jsModuleRuntime=[...e.jsModuleRuntime||[],...t.jsModuleRuntime||[]]),void 0!==t.wasmSymbols&&(t.wasmSymbols=[...e.wasmSymbols||[],...t.wasmSymbols||[]]),void 0!==t.wasmNative&&(t.wasmNative=[...e.wasmNative||[],...t.wasmNative||[]]),void 0!==t.icu&&(t.icu=[...e.icu||[],...t.icu||[]]),void 0!==t.satelliteResources&&(t.satelliteResources=function(e,o){if(e===o)return e;for(const t in o)e[t]=[...e[t]||[],...o[t]||[]];return e}(e.satelliteResources||{},t.satelliteResources||{})),void 0!==t.modulesAfterConfigLoaded&&(t.modulesAfterConfigLoaded=[...e.modulesAfterConfigLoaded||[],...t.modulesAfterConfigLoaded||[]]),void 0!==t.modulesAfterRuntimeReady&&(t.modulesAfterRuntimeReady=[...e.modulesAfterRuntimeReady||[],...t.modulesAfterRuntimeReady||[]]),void 0!==t.extensions&&(t.extensions={...e.extensions||{},...t.extensions||{}}),void 0!==t.vfs&&(t.vfs=[...e.vfs||[],...t.vfs||[]]),Object.assign(e,t)}function Ae(){const e=ke.config;if(e.environmentVariables=e.environmentVariables||{},e.runtimeOptions=e.runtimeOptions||[],e.resources=e.resources||{assembly:[],jsModuleNative:[],jsModuleRuntime:[],wasmNative:[],vfs:[],satelliteResources:{}},e.assets){ke.diagnosticTracing&&b("config.assets is deprecated, use config.resources instead");for(const o of e.assets){const t={};switch(o.behavior){case"assembly":t.assembly=[o];break;case"pdb":t.pdb=[o];break;case"resource":t.satelliteResources={},t.satelliteResources[o.culture]=[o];break;case"icu":t.icu=[o];break;case"symbols":t.wasmSymbols=[o];break;case"vfs":t.vfs=[o];break;case"dotnetwasm":t.wasmNative=[o];break;case"js-module-runtime":t.jsModuleRuntime=[o];break;case"js-module-native":t.jsModuleNative=[o];break;case"js-module-diagnostics":t.jsModuleDiagnostics=[o];break;case"js-module-dotnet":break;default:throw new Error(`Unexpected behavior ${o.behavior} of asset ${o.name}`)}_e(e.resources,t)}}e.debugLevel,void 0===e.virtualWorkingDirectory&&(e.virtualWorkingDirectory=Ue),e.applicationEnvironment||(e.applicationEnvironment="Production"),e.applicationCulture&&(e.environmentVariables.LANG=`${e.applicationCulture}.UTF-8`),Pe.diagnosticTracing=ke.diagnosticTracing=!!e.diagnosticTracing,Pe.waitForDebugger=e.waitForDebugger,ke.maxParallelDownloads=e.maxParallelDownloads||ke.maxParallelDownloads,ke.enableDownloadRetry=void 0!==e.enableDownloadRetry?e.enableDownloadRetry:ke.enableDownloadRetry}let xe=!1;async function Te(e){var o;if(xe)await ke.afterConfigLoaded.promise;else try{if(xe=!0,Ae(),await he(null===(o=ke.config.resources)||void 0===o?void 0:o.modulesAfterConfigLoaded),await be("onRuntimeConfigLoaded",[ke.config]),e.onConfigLoaded)try{await e.onConfigLoaded(ke.config,Oe),Ae()}catch(e){throw _("onConfigLoaded() failed",e),e}Ae(),ke.afterConfigLoaded.promise_control.resolve(ke.config)}catch(o){const t=`Failed to initialize config ${o} ${null==o?void 0:o.stack}`;throw ke.config=e.config=Object.assign(ke.config,{message:t,error:o,isError:!0}),Xe(1,new Error(t)),o}}function Ee(){return!!globalThis.navigator&&(ke.isChromium||ke.isFirefox)}"function"==typeof importScripts&&(globalThis.dotnetSidecar=!0);const Re="object"==typeof process&&"object"==typeof process.versions&&"string"==typeof process.versions.node,je="function"==typeof importScripts,De=je&&"undefined"!=typeof dotnetSidecar,Ce=je&&!De,Me="object"==typeof window||je&&!Re,Se=!Me&&!Re,Ue="/";let Pe={},ke={},Ie={},Oe={},$e={},Le=!1;const Ne={},ze={config:Ne},Fe={mono:{},binding:{},internal:$e,module:ze,loaderHelpers:ke,runtimeHelpers:Pe,diagnosticHelpers:Ie,api:Oe};function We(e,o){if(e)return;const t="Assert failed: "+("function"==typeof o?o():o),n=new Error(t);_(t,n),Pe.nativeAbort(n)}function Ve(){return void 0!==ke.exitCode}function Be(){return Pe.runtimeReady&&!Ve()}function Je(){Ve()&&We(!1,`.NET runtime already exited with ${ke.exitCode} ${ke.exitReason}. You can use dotnet.runMain() which doesn't exit the runtime.`),Pe.runtimeReady||We(!1,".NET runtime didn't start yet. Please call dotnet.create() first.")}function He(){Me&&(globalThis.addEventListener("unhandledrejection",eo),globalThis.addEventListener("error",oo))}let Qe,qe;function Ge(){Qe=ze.onAbort,qe=ze.onExit,ze.onAbort=Ke,ze.onExit=Ze}function Ze(e){qe&&qe(e),Xe(e,ke.exitReason)}function Ke(e){Qe&&Qe(e||ke.exitReason),Xe(1,e||ke.exitReason)}function Xe(e,o){var t;const n=o&&"object"==typeof o;e=n&&"number"==typeof o.status?o.status:void 0===e?-1:e;const r=n&&"string"==typeof o.message?o.message:""+o;(o=n?o:Pe.ExitStatus?function(e,o){const t=new Pe.ExitStatus(e);return t.message=o,t.toString=()=>o,t}(e,r):new Error("Exit with code "+e+" "+r)).status=e,o.message||(o.message=r);const s=""+(o.stack||(new Error).stack);try{Object.defineProperty(o,"stack",{get:()=>s})}catch(e){}const i=!!o.silent;if(o.silent=!0,Ve())ke.diagnosticTracing&&b("mono_exit called after exit");else{try{ze.onAbort==Ke&&(ze.onAbort=Qe),ze.onExit==Ze&&(ze.onExit=qe),Me&&(globalThis.removeEventListener("unhandledrejection",eo),globalThis.removeEventListener("error",oo)),Pe.runtimeReady?(Pe.jiterpreter_dump_stats&&Pe.jiterpreter_dump_stats(!1),0===e&&(null===(t=ke.config)||void 0===t?void 0:t.interopCleanupOnExit)&&Pe.forceDisposeProxies(!0,!0)):(ke.diagnosticTracing&&b(`abort_startup, reason: ${o}`),function(e){ke.allDownloadsQueued.promise_control.reject(e),ke.allDownloadsFinished.promise_control.reject(e),ke.afterConfigLoaded.promise_control.reject(e),ke.wasmCompilePromise.promise_control.reject(e),ke.runtimeModuleLoaded.promise_control.reject(e),Pe.dotnetReady&&(Pe.dotnetReady.promise_control.reject(e),Pe.afterInstantiateWasm.promise_control.reject(e),Pe.afterPreRun.promise_control.reject(e),Pe.beforeOnRuntimeInitialized.promise_control.reject(e),Pe.afterOnRuntimeInitialized.promise_control.reject(e),Pe.afterPostRun.promise_control.reject(e))}(o))}catch(e){v("mono_exit A failed",e)}try{i||(function(e,o){if(0!==e&&o){const e=Pe.ExitStatus&&o instanceof Pe.ExitStatus?b:_;"string"==typeof o?e(o):(void 0===o.stack&&(o.stack=(new Error).stack+""),o.message?e(Pe.stringify_as_error_with_stack?Pe.stringify_as_error_with_stack(o.message+"\n"+o.stack):o.message+"\n"+o.stack):e(JSON.stringify(o)))}!Ce&&ke.config&&(ke.config.logExitCode?ke.config.forwardConsole?T("WASM EXIT "+e):y("WASM EXIT "+e):ke.config.forwardConsole&&T())}(e,o),function(e){if(Me&&!Ce&&ke.config&&ke.config.appendElementOnExit&&document){const o=document.createElement("label");o.id="tests_done",0!==e&&(o.style.background="red"),o.innerHTML=""+e,document.body.appendChild(o)}}(e))}catch(e){v("mono_exit B failed",e)}ke.exitCode=e,ke.exitReason||(ke.exitReason=o),!Ce&&Pe.runtimeReady&&ze.runtimeKeepalivePop()}if(ke.config&&ke.config.asyncFlushOnExit&&0===e)throw(async()=>{try{await async function(){if(Re)try{const e=await import(/*! webpackIgnore: true */"process"),o=e=>new Promise((o,t)=>{e.on("error",t),e.end("","utf8",o)}),t=o(e.stderr),n=o(e.stdout);let r;const s=new Promise(e=>{r=setTimeout(()=>e("timeout"),1e3)});await Promise.race([Promise.all([n,t]),s]),clearTimeout(r)}catch(e){_(`flushing std* streams failed: ${e}`)}}()}finally{Ye(e,o)}})(),o;Ye(e,o)}function Ye(e,o){if(Pe.runtimeReady&&Pe.nativeExit)try{Pe.nativeExit(e)}catch(e){!Pe.ExitStatus||e instanceof Pe.ExitStatus||v("set_exit_code_and_quit_now failed: "+e.toString())}if(0!==e||!Me)throw Re?process.exit(e):Pe.quit&&Pe.quit(e,o),o}function eo(e){to(e,e.reason,"rejection")}function oo(e){to(e,e.error,"error")}function to(e,o,t){e.preventDefault();try{o||(o=new Error("Unhandled "+t)),void 0===o.stack&&(o.stack=(new Error).stack),o.stack=o.stack+"",o.silent||(_("Unhandled error:",o),Xe(1,o))}catch(e){}}!function(n){if(Le)throw new Error("Loader module already loaded");Le=!0,Pe=n.runtimeHelpers,ke=n.loaderHelpers,Ie=n.diagnosticHelpers,Oe=n.api,$e=n.internal,Object.assign(Oe,{INTERNAL:$e,invokeLibraryInitializers:be}),Object.assign(n.module,{config:ye(Ne,{environmentVariables:{}})});const a={mono_wasm_bindings_is_ready:!1,config:n.module.config,diagnosticTracing:!1,nativeAbort:e=>{throw e||new Error("abort")},nativeExit:e=>{throw new Error("exit:"+e)}},l={gitHash:"d203efbcc95e6e682202de9bfe890a1bfd20a3f9",config:n.module.config,diagnosticTracing:!1,maxParallelDownloads:16,enableDownloadRetry:!0,_loaded_files:[],loadedFiles:[],loadedAssemblies:[],libraryInitializers:[],workerNextNumber:1,actual_downloaded_assets_count:0,actual_instantiated_assets_count:0,expected_downloaded_assets_count:0,expected_instantiated_assets_count:0,afterConfigLoaded:r(),allDownloadsQueued:r(),allDownloadsFinished:r(),wasmCompilePromise:r(),runtimeModuleLoaded:r(),loadingWorkers:r(),is_exited:Ve,is_runtime_running:Be,assert_runtime_running:Je,mono_exit:Xe,createPromiseController:r,getPromiseController:s,assertIsControllablePromise:i,mono_download_assets:oe,resolve_single_asset_path:Y,setup_proxy_console:x,set_thread_prefix:h,installUnhandledErrorHandler:He,retrieve_asset_download:re,invokeLibraryInitializers:be,isDebuggingSupported:Ee,exceptionsFinal:e,simd:t,relaxedSimd:o};Object.assign(Pe,a),Object.assign(ke,l)}(Fe);let no,ro,so,io=!1,ao=!1;async function lo(e){if(!ao){if(ao=!0,Me&&ke.config.forwardConsole&&void 0!==globalThis.WebSocket&&x("main",globalThis.console,globalThis.location.origin),ze||We(!1,"Null moduleConfig"),ke.config||We(!1,"Null moduleConfig.config"),"function"==typeof e){const o=e(Fe.api);if(o.ready)throw new Error("Module.ready couldn't be redefined.");Object.assign(ze,o),ve(ze,o)}else{if("object"!=typeof e)throw new Error("Can't use moduleFactory callback of createDotnetRuntime function.");ve(ze,e)}await S(ze)}}async function co(e){return await lo(e),ke.config.exitOnUnhandledError&&He(),Ge(),async function(){var e;await Te(ze),ne();const o=uo();(async function(){try{const e=Y("dotnetwasm");await se(e),e&&e.pendingDownloadInternal&&e.pendingDownloadInternal.response||We(!1,"Can't load dotnet.native.wasm");const o=await e.pendingDownloadInternal.response,t=o.headers&&o.headers.get?o.headers.get("Content-Type"):void 0;let n;if("function"==typeof WebAssembly.compileStreaming&&"application/wasm"===t)n=await WebAssembly.compileStreaming(o);else{Me&&"application/wasm"!==t&&v('WebAssembly resource does not have the expected content type "application/wasm", so falling back to slower ArrayBuffer instantiation.');const e=await o.arrayBuffer();ke.diagnosticTracing&&b("instantiate_wasm_module buffered"),n=Se?await Promise.resolve(new WebAssembly.Module(e)):await WebAssembly.compile(e)}e.pendingDownloadInternal=null,e.pendingDownload=null,e.buffer=null,e.moduleExports=null,ke.wasmCompilePromise.promise_control.resolve(n)}catch(e){ke.wasmCompilePromise.promise_control.reject(e)}})(),setTimeout(async()=>{try{D(),await oe()}catch(e){Xe(1,e)}},0);const t=await Promise.all(o);return await fo(t),await Pe.dotnetReady.promise,await he(null===(e=ke.config.resources)||void 0===e?void 0:e.modulesAfterRuntimeReady),await be("onRuntimeReady",[Fe.api]),Oe}()}function uo(){const e=Y("js-module-runtime"),o=Y("js-module-native");if(no&&ro)return[no,ro,so];"object"==typeof e.moduleExports?no=e.moduleExports:(ke.diagnosticTracing&&b(`Attempting to import '${e.resolvedUrl}' for ${e.name}`),no=import(/*! webpackIgnore: true */e.resolvedUrl)),"object"==typeof o.moduleExports?ro=o.moduleExports:(ke.diagnosticTracing&&b(`Attempting to import '${o.resolvedUrl}' for ${o.name}`),ro=import(/*! webpackIgnore: true */o.resolvedUrl));const t=X("js-module-diagnostics");return t&&("object"==typeof t.moduleExports?so=t.moduleExports:(ke.diagnosticTracing&&b(`Attempting to import '${t.resolvedUrl}' for ${t.name}`),so=import(/*! webpackIgnore: true */t.resolvedUrl))),[no,ro,so]}async function fo(e){const{initializeExports:o,initializeReplacements:t,configureRuntimeStartup:n,configureEmscriptenStartup:r,configureWorkerStartup:s,setRuntimeGlobals:i,passEmscriptenInternals:a}=e[0],{default:l}=e[1],c=e[2];i(Fe),o(Fe),c&&c.setRuntimeGlobals(Fe),await n(ze),ke.runtimeModuleLoaded.promise_control.resolve(),l(()=>(Object.assign(ze,{__dotnet_runtime:{initializeReplacements:t,configureEmscriptenStartup:r,configureWorkerStartup:s,passEmscriptenInternals:a}}),ze)).catch(e=>{if(e.message&&e.message.toLowerCase().includes("out of memory"))throw new Error(".NET runtime has failed to start, because too much memory was requested. Please decrease the memory by adjusting EmccMaximumHeapSize.");throw e})}Ce&&async function(){(function(){const e=new MessageChannel,o=e.port1,t=e.port2;o.addEventListener("message",e=>{!function(e){const o=JSON.parse(e.config),t=JSON.parse(e.monoThreadInfo);ze.config=o,ze.wasmModule=e.wasmModule,ze.wasmMemory=e.wasmMemory,ze.handlers=e.handlers,io?ke.diagnosticTracing&&b("mono config already received"):(ye(ke.config,o),Pe.monoThreadInfo=t,Ae(),ke.diagnosticTracing&&b("mono config received"),io=!0,ke.afterConfigLoaded.promise_control.resolve(ke.config),Me&&o.forwardConsole&&void 0!==globalThis.WebSocket&&ke.setup_proxy_console("worker-idle",console,globalThis.location.origin))}(e.data),o.close(),t.close()},{once:!0}),o.start(),self.postMessage({[a]:{monoCmd:"preload",port:t}},[t])})(),await ke.afterConfigLoaded.promise,function(){const e=ke.config;e.assets||We(!1,"config.assets must be defined");for(const o of e.assets)K(o),q[o.behavior]&&N.push(o)}();const e=uo(),o=await Promise.all(e);return globalThis.name="em-pthread",await fo(o),ke.config.exitOnUnhandledError&&He(),Ge(),Me&&ke.config.forwardConsole&&void 0!==globalThis.WebSocket&&x("main",globalThis.console,globalThis.location.origin),await S(ze),await oe(),self.dispatchEvent(new MessageEvent("message",{data:{cmd:1,handlers:ze.handlers,wasmMemory:ze.wasmMemory,wasmModule:ze.wasmModule}})),ze}().catch(e=>Xe(1,e));const mo=new class{withModuleConfig(e){try{return ve(ze,e),this}catch(e){throw Xe(1,e),e}}withInterpreterPgo(e,o){try{return ye(Ne,{interpreterPgo:e,interpreterPgoSaveDelay:o}),Ne.runtimeOptions?Ne.runtimeOptions.push("--interp-pgo-recording"):Ne.runtimeOptions=["--interp-pgo-recording"],this}catch(e){throw Xe(1,e),e}}withConfig(e){try{return ye(Ne,e),this}catch(e){throw Xe(1,e),e}}withConfigSrc(e){return this}withVirtualWorkingDirectory(e){try{return e&&"string"==typeof e||We(!1,"must be directory path"),ye(Ne,{virtualWorkingDirectory:e}),this}catch(e){throw Xe(1,e),e}}withEnvironmentVariable(e,o){try{const t={};return t[e]=o,ye(Ne,{environmentVariables:t}),this}catch(e){throw Xe(1,e),e}}withEnvironmentVariables(e){try{return e&&"object"==typeof e||We(!1,"must be dictionary object"),ye(Ne,{environmentVariables:e}),this}catch(e){throw Xe(1,e),e}}withDiagnosticTracing(e){try{return"boolean"!=typeof e&&We(!1,"must be boolean"),ye(Ne,{diagnosticTracing:e}),this}catch(e){throw Xe(1,e),e}}withDebugging(e){try{return null!=e&&"number"==typeof e||We(!1,"must be number"),ye(Ne,{debugLevel:e}),this}catch(e){throw Xe(1,e),e}}withApplicationArguments(...e){try{return e&&Array.isArray(e)||We(!1,"must be array of strings"),ye(Ne,{applicationArguments:e}),this}catch(e){throw Xe(1,e),e}}withRuntimeOptions(e){try{return e&&Array.isArray(e)||We(!1,"must be array of strings"),Ne.runtimeOptions?Ne.runtimeOptions.push(...e):Ne.runtimeOptions=e,this}catch(e){throw Xe(1,e),e}}withMainAssembly(e){try{return ye(Ne,{mainAssemblyName:e}),this}catch(e){throw Xe(1,e),e}}withApplicationArgumentsFromQuery(){try{if(!globalThis.window)throw new Error("Missing window to the query parameters from");if(void 0===globalThis.URLSearchParams)throw new Error("URLSearchParams is supported");const e=new URLSearchParams(globalThis.window.location.search).getAll("arg");return this.withApplicationArguments(...e)}catch(e){throw Xe(1,e),e}}withApplicationEnvironment(e){try{return ye(Ne,{applicationEnvironment:e}),this}catch(e){throw Xe(1,e),e}}withApplicationCulture(e){try{return ye(Ne,{applicationCulture:e}),this}catch(e){throw Xe(1,e),e}}withResourceLoader(e){try{return ke.loadBootResource=e,this}catch(e){throw Xe(1,e),e}}async download(){try{await async function(){lo(ze),await Te(ze),ne(),D(),oe(),await ke.allDownloadsFinished.promise}()}catch(e){throw Xe(1,e),e}}async create(){try{return this.instance||(this.instance=await async function(){return await co(ze),Fe.api}()),this.instance}catch(e){throw Xe(1,e),e}}run(){return this.runMainAndExit()}async runMainAndExit(){try{return ze.config||We(!1,"Null moduleConfig.config"),this.instance||await this.create(),this.instance.runMainAndExit()}catch(e){throw Xe(1,e),e}}async runMain(){try{return ze.config||We(!1,"Null moduleConfig.config"),this.instance||await this.create(),this.instance.runMain()}catch(e){throw Xe(1,e),e}}},go=Xe,po=co;Se||"function"==typeof globalThis.URL||We(!1,"This browser/engine doesn't support URL API. Please use a modern version."),"function"!=typeof globalThis.BigInt64Array&&We(!1,"This browser/engine doesn't support BigInt64Array API. Please use a modern version. See also https://learn.microsoft.com/aspnet/core/blazor/supported-platforms"),globalThis.performance&&"function"==typeof globalThis.performance.now||We(!1,"This browser/engine doesn't support performance.now. Please use a modern version."),Se||globalThis.crypto&&"object"==typeof globalThis.crypto.subtle||We(!1,"This engine doesn't support crypto.subtle. Please use a modern version."),Se||globalThis.crypto&&"function"==typeof globalThis.crypto.getRandomValues||We(!1,"This engine doesn't support crypto.getRandomValues. Please use a modern version."),Re&&"function"!=typeof process.exit&&We(!1,"This engine doesn't support process.exit. Please use a modern version."),mo.withConfig(/*json-start*/{
  "mainAssemblyName": "Fluint.Browser",
  "resources": {
    "hash": "sha256-xKkLZhGO30AkT+uHM4VIrLceFNjU5X7lOAGnDljOALA=",
    "jsModuleNative": [
      {
        "name": "dotnet.native.td7eakwcdu.js"
      }
    ],
    "jsModuleRuntime": [
      {
        "name": "dotnet.runtime.er77secmon.js"
      }
    ],
    "wasmNative": [
      {
        "name": "dotnet.native.c3bxnsqmt0.wasm",
        "hash": "sha256-aD2tEhkJNsVGkQE+niRkl+i/1lI+JHZB94zd5HnlPz0=",
        "cache": "force-cache"
      }
    ],
    "coreAssembly": [
      {
        "payloadSize": 2229840,
        "virtualPath": "System.Private.CoreLib.wasm",
        "name": "System.Private.CoreLib.msh2bynbqb.wasm",
        "hash": "sha256-lqlCJSn8R6cOV1nLzkFplAgws7X67SyxKfC2L4Zpqfw=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 44624,
        "virtualPath": "System.Runtime.InteropServices.JavaScript.wasm",
        "name": "System.Runtime.InteropServices.JavaScript.5qvh40k1ts.wasm",
        "hash": "sha256-I0HkLAZ9X3StRuXXeVL1sx4TjMHyKX1+5mE3omYl+BY=",
        "cache": "force-cache"
      }
    ],
    "assembly": [
      {
        "payloadSize": 106064,
        "virtualPath": "Fluint.Browser.wasm",
        "name": "Fluint.Browser.18d3chb8at.wasm",
        "hash": "sha256-sYUAXv4V0eFY5MraZ5QamqmlS7Ia5/ZrxRyN5ptlkV4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 81488,
        "virtualPath": "Fluint.Commander.wasm",
        "name": "Fluint.Commander.aecq1q4gi5.wasm",
        "hash": "sha256-vrWYTTqw4UXbZ8mcJBButMXjvc45sqNg/R9vPaKR33k=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 47184,
        "virtualPath": "Fluint.Configuration.Base.wasm",
        "name": "Fluint.Configuration.Base.2a34qdi7r5.wasm",
        "hash": "sha256-ZoiGb/SSS7W1ymefDDwGFPheoxE9/fF3gjrShwYssag=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 11856,
        "virtualPath": "Fluint.Diagnostics.Base.wasm",
        "name": "Fluint.Diagnostics.Base.jiee5ccoe3.wasm",
        "hash": "sha256-BSrRppF3qtyCl6vvPyh4W4L52Xs/aCO0g/FNDKcRezM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 1854544,
        "virtualPath": "Fluint.Editor.Map.wasm",
        "name": "Fluint.Editor.Map.lf724afdi6.wasm",
        "hash": "sha256-Ia5nPHiKiBd3kfsJ0YmsENmpgtQSJYxti0kpMPDQNYY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 149584,
        "virtualPath": "Fluint.Graphics.API.Common.wasm",
        "name": "Fluint.Graphics.API.Common.48zxt6vs1p.wasm",
        "hash": "sha256-lDVWCUcDnnVerjkiH5UcoUj83vTjPIswds7FEvlrM30=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 62032,
        "virtualPath": "Fluint.Graphics.API.GLCommon.wasm",
        "name": "Fluint.Graphics.API.GLCommon.if2e150unj.wasm",
        "hash": "sha256-MqcYLI6c5E3QhHz2Y4cz7mnmhyOcrxkFuOP6jUSvyd8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 14928,
        "virtualPath": "Fluint.Graphics.API.WebGL.wasm",
        "name": "Fluint.Graphics.API.WebGL.hmprnmg22s.wasm",
        "hash": "sha256-eclKFpLOBv07pe4vkJzA73wLUcvHlxnwfxeKfBVlQ1M=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 11344,
        "virtualPath": "Fluint.Input.Base.wasm",
        "name": "Fluint.Input.Base.moj9ep87mz.wasm",
        "hash": "sha256-GiKqbcXtA1iQ459fGLlPv7Kase6igiIIzUCNWeBtJns=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 18000,
        "virtualPath": "Fluint.Jobs.Base.wasm",
        "name": "Fluint.Jobs.Base.jrnhw3rl6y.wasm",
        "hash": "sha256-j47gFN3+yLNwVK5jz9IXTU4PZ1Y01E89kyRuA3rbmes=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 1776208,
        "virtualPath": "Fluint.Layer.wasm",
        "name": "Fluint.Layer.jzhmhdt2j2.wasm",
        "hash": "sha256-j1lqgORE9OIaGyQnLFCbbQjaWDG010ho0mTXNhY7nwU=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 81488,
        "virtualPath": "Fluint.Levels.Blocks.wasm",
        "name": "Fluint.Levels.Blocks.99sdbjz9cl.wasm",
        "hash": "sha256-TVcdTgoTr2IM7HKwi6fen9Iu+Dfs3W/9H/Jzp8tn/74=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 99920,
        "virtualPath": "Fluint.Levels.Checks.wasm",
        "name": "Fluint.Levels.Checks.8flnqkoa35.wasm",
        "hash": "sha256-zAmBIUAKEr23YHA42tVQxr0srzcmwXIlt1KVrniGNfg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 300624,
        "virtualPath": "Fluint.Levels.Commands.wasm",
        "name": "Fluint.Levels.Commands.ph90kxcc1w.wasm",
        "hash": "sha256-DaiAtuKvDec+T9Wb48DGmVylRgxhGzUoa5mL6I0ACYM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 143952,
        "virtualPath": "Fluint.Levels.Editor.wasm",
        "name": "Fluint.Levels.Editor.48p7lj5nia.wasm",
        "hash": "sha256-dOxWucWcUFhUkOh7inxfVSJjdkpkZhueAJXMd6BR/IE=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 85584,
        "virtualPath": "Fluint.Levels.Export.wasm",
        "name": "Fluint.Levels.Export.m49tk0vg44.wasm",
        "hash": "sha256-iqivaC9rP8+5DKhW0AzG40Vu4DWV+M5IPf+NFCWGFaQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 72272,
        "virtualPath": "Fluint.Levels.Looks.wasm",
        "name": "Fluint.Levels.Looks.x6gffkozpa.wasm",
        "hash": "sha256-uX5N6Gl26mBLfwlpyEdjH8iBO2AyVSJnf9B7D4zQuEQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 473168,
        "virtualPath": "Fluint.Levels.Operations.wasm",
        "name": "Fluint.Levels.Operations.sa8rqmxc72.wasm",
        "hash": "sha256-PBud1y816UySDGnwNm9OLI46ysc14jAimJZ7JBKbch4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 107600,
        "virtualPath": "Fluint.Levels.Queries.wasm",
        "name": "Fluint.Levels.Queries.eeyqktqrnx.wasm",
        "hash": "sha256-prhroM3ekXRWgFvIer1kLvB6KR8+K6nmKt2VTuOp7Y4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 92752,
        "virtualPath": "Fluint.Levels.Rendering.wasm",
        "name": "Fluint.Levels.Rendering.9bjp8oe36b.wasm",
        "hash": "sha256-+8lBoRergw7WOVXo05+2ucnsj7ToFeKfvKw9o/wU72Y=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 17488,
        "virtualPath": "Fluint.Localization.Base.wasm",
        "name": "Fluint.Localization.Base.ovcafxw7l9.wasm",
        "hash": "sha256-TE1qGw4ckNbF1dk0SLmx6rvfqd0bZSDTffxk06x5TCY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 85584,
        "virtualPath": "Fluint.Measuring.Editor.wasm",
        "name": "Fluint.Measuring.Editor.xwud5zb9mh.wasm",
        "hash": "sha256-wV5OdtCgVz0b4o+0arq5qDHn/AvjeIL7Wc3U2XfCIyA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 69200,
        "virtualPath": "Fluint.Measuring.wasm",
        "name": "Fluint.Measuring.t3kpv5ch2w.wasm",
        "hash": "sha256-CeX6clH82gQnzu+zW1EWj+dzq7yFIqOe8HdusUZCpxQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 29264,
        "virtualPath": "Fluint.Projects.wasm",
        "name": "Fluint.Projects.nv7bcfmpxq.wasm",
        "hash": "sha256-XTuMTqZ9+1qAfQc9RAoi+EgqHOtb8La6iQaQ2ctrE6g=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 54864,
        "virtualPath": "Fluint.SDK.Base.wasm",
        "name": "Fluint.SDK.Base.t0jbyo2l3m.wasm",
        "hash": "sha256-86jc7gXljFiNf2YXsVJrvAHL76mwpOUKyIuSU1zb9zc=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 51280,
        "virtualPath": "Fluint.SDK.Commands.Base.wasm",
        "name": "Fluint.SDK.Commands.Base.w8ujzi57wm.wasm",
        "hash": "sha256-4Lq1DJsbrMBT4LjUfMNcU39c1gCQbjK9hsyRBrAbJ2w=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 28752,
        "virtualPath": "Fluint.Scripts.Commands.wasm",
        "name": "Fluint.Scripts.Commands.e2fi58yy0h.wasm",
        "hash": "sha256-Ov6kvdZWRxK+TPEk27Qx5HnnwbajkiXvAH9hbGFUc7k=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 114768,
        "virtualPath": "Fluint.Scripts.Editor.wasm",
        "name": "Fluint.Scripts.Editor.u5a59f565s.wasm",
        "hash": "sha256-stc/fvnq9u0PlIUjW3ve6+iFK4ptPWyHbJZkgofZLZE=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 102480,
        "virtualPath": "Fluint.Scripts.Engine.wasm",
        "name": "Fluint.Scripts.Engine.fupwrcbwd0.wasm",
        "hash": "sha256-KVo6KJ38f/62LintQLB+1eGqAyBFECw7MJsg17zzmlo=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 35920,
        "virtualPath": "Fluint.Scripts.Materials.wasm",
        "name": "Fluint.Scripts.Materials.de69oj7h0e.wasm",
        "hash": "sha256-pXzrcYc+wuBCbDo8gEAo3n9FS+KekTp04t6cfnEZOec=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 86608,
        "virtualPath": "Fluint.Scripts.Panel.wasm",
        "name": "Fluint.Scripts.Panel.bkxo0jqwkh.wasm",
        "hash": "sha256-FXScHVjVX4SyUyTZ9Jm8NzOamKN39adO+KilWEtP1Tg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 42064,
        "virtualPath": "Fluint.Scripts.Shaders.wasm",
        "name": "Fluint.Scripts.Shaders.e5a94cs8zo.wasm",
        "hash": "sha256-XnAYTAgFsvHCeRW7dXugbyjiCLppA2wW3WvA+cP/Ef8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 169552,
        "virtualPath": "Fluint.Showings.wasm",
        "name": "Fluint.Showings.wpbghizvv7.wasm",
        "hash": "sha256-VMhiv+upg6FNeJBcFoPajKQ5eJPfjHbf/MdE8C7utMQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 343120,
        "virtualPath": "Fluint.UI.Base.wasm",
        "name": "Fluint.UI.Base.gvljn3jzdm.wasm",
        "hash": "sha256-fEiBYMa1N1wsz7dpsQPqveAf+V8PP93ylZ3qQXQ29aY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 27728,
        "virtualPath": "Fluint.VirtualFileSystem.Base.wasm",
        "name": "Fluint.VirtualFileSystem.Base.mepyphxhms.wasm",
        "hash": "sha256-4l1YXlhyM77EgWCipTECR4UlRGwJ6eMEeRkcSGIjQWM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 10832,
        "virtualPath": "Fluint.Windowing.Base.wasm",
        "name": "Fluint.Windowing.Base.ucpz38a3p6.wasm",
        "hash": "sha256-Hs4dGNx2BBUXIIr0wY2/esZmVOrC/IDbo8UR7J/1Ntk=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 28752,
        "virtualPath": "Fluint.Windowing.Browser.wasm",
        "name": "Fluint.Windowing.Browser.xr1vij5zhp.wasm",
        "hash": "sha256-Q1fPaSeOR5vK8kesc/x1QuTbVAj6vpW7X2AxBLV93ho=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 317008,
        "virtualPath": "ImGui.NET.wasm",
        "name": "ImGui.NET.zaksx83ig3.wasm",
        "hash": "sha256-y+Zgrq6RIsc3Ep5tSNMHgTpobqrGgpA5ALrV5amWlw4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 229456,
        "virtualPath": "Microsoft.CSharp.wasm",
        "name": "Microsoft.CSharp.2078hnvmy9.wasm",
        "hash": "sha256-jk3/PRDi3IvDKTZHc8c7Hwx8vLOtItcZUvZyk0yKkW8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 13904,
        "virtualPath": "Microsoft.DotNet.PlatformAbstractions.wasm",
        "name": "Microsoft.DotNet.PlatformAbstractions.yau8uibbr1.wasm",
        "hash": "sha256-lt5nIM7okzujTIf5FfP+hAPuxWpwjYtTCATd1ibvRMw=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 37968,
        "virtualPath": "Microsoft.Extensions.DependencyModel.wasm",
        "name": "Microsoft.Extensions.DependencyModel.yecnsrnlnu.wasm",
        "hash": "sha256-ZsmNsYt/wmLMYBJs9BKvTZf/cHDpGwGU9VIbTKqRAL8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "Microsoft.Win32.Primitives.wasm",
        "name": "Microsoft.Win32.Primitives.daxjqlmdmc.wasm",
        "hash": "sha256-u2KNakYQhvT8vXmxd8YC9ZoycVMYr1iWCwmpWxDRz70=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 380496,
        "virtualPath": "Newtonsoft.Json.wasm",
        "name": "Newtonsoft.Json.k8gdcla0is.wasm",
        "hash": "sha256-jMyKrijOKzCw+UyFGzncqauIY+svj9SEEWHsl515sKY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 92240,
        "virtualPath": "OpenTK.Audio.OpenAL.wasm",
        "name": "OpenTK.Audio.OpenAL.28qw79vdmh.wasm",
        "hash": "sha256-Plj/cyJEPAORRmg3cyazPIOThBS+UY+9n9hKjWJwDrs=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 46160,
        "virtualPath": "OpenTK.Compute.wasm",
        "name": "OpenTK.Compute.h2uah7z8tx.wasm",
        "hash": "sha256-R+zntDWqXNT1PcSCuiFzsioOukgujkqPLT3iFB++yDk=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 8272,
        "virtualPath": "OpenTK.Core.wasm",
        "name": "OpenTK.Core.tkdnk3y8oj.wasm",
        "hash": "sha256-g7vYkd1Y4WuDZKPQvg0nR/7qHaL4jEmDz+vV2Kobu+Y=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 69200,
        "virtualPath": "OpenTK.Graphics.wasm",
        "name": "OpenTK.Graphics.47ojdtkhqz.wasm",
        "hash": "sha256-QEJ1AcS2je5JMdPFhaQWT5jS1hXn0D4yRB/D4t9q7is=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 8272,
        "virtualPath": "OpenTK.Input.wasm",
        "name": "OpenTK.Input.rk9j2rm5ai.wasm",
        "hash": "sha256-O+WkZU7akwYzD4xNVNzO2fXKLL/hPaYk3DxuJ27MeF0=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 355408,
        "virtualPath": "OpenTK.Mathematics.wasm",
        "name": "OpenTK.Mathematics.15ir56vaxj.wasm",
        "hash": "sha256-a/5tKPNGHKzGVNq7fd9O7Lk7AOHJxMiMXofhvzusMGM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 13392,
        "virtualPath": "OpenTK.Windowing.Common.wasm",
        "name": "OpenTK.Windowing.Common.310sd1yxmn.wasm",
        "hash": "sha256-JyBkSzjLOnlOH/lXB/Gob0a2OtGiVtUadQDm5P5w9JA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 59472,
        "virtualPath": "OpenTK.Windowing.Desktop.wasm",
        "name": "OpenTK.Windowing.Desktop.wld61lki55.wasm",
        "hash": "sha256-nKBbKX38OiCbTGbktmOKatAmre+oJIOwarFZ2hV3uEc=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 50768,
        "virtualPath": "OpenTK.Windowing.GraphicsLibraryFramework.wasm",
        "name": "OpenTK.Windowing.GraphicsLibraryFramework.3riebzjvk3.wasm",
        "hash": "sha256-b53w+ESeotQqqrPo4BpWYT2Xc2cLfYT0AvsBExumYc4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 38480,
        "virtualPath": "Serilog.Sinks.Console.wasm",
        "name": "Serilog.Sinks.Console.4jdsn7phmk.wasm",
        "hash": "sha256-gPa8kqWOxnQxbRqhK/8x3+2E8BV6iUmVuoEeOhGt6G0=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 36432,
        "virtualPath": "Serilog.Sinks.File.wasm",
        "name": "Serilog.Sinks.File.szfa4qhb1h.wasm",
        "hash": "sha256-iJT7+Hb3Unbgma9wMkoUSeJZjEG7gfI6wJyi8O3attY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 70736,
        "virtualPath": "Serilog.wasm",
        "name": "Serilog.og6pff4n13.wasm",
        "hash": "sha256-CAjtvUFJgxWmQFrlkgP6NQ0NVS2ZHI8sNBHB6vU974o=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 30288,
        "virtualPath": "Silk.NET.Core.wasm",
        "name": "Silk.NET.Core.9o93c4hx1i.wasm",
        "hash": "sha256-R0AArzzmxN+5P72IlubS+oPCij0bxllwpWgVpBtOedY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 164944,
        "virtualPath": "Silk.NET.SPIRV.Cross.wasm",
        "name": "Silk.NET.SPIRV.Cross.wz592oaikv.wasm",
        "hash": "sha256-ZLePRUAXgLS6M7kjlsXlDsRTgE2RWVpgzH4KKRjzIac=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 219728,
        "virtualPath": "Silk.NET.SPIRV.wasm",
        "name": "Silk.NET.SPIRV.9m1w9sd53w.wasm",
        "hash": "sha256-z4Ya+Q2LnU2dNyuQCuIEi3lNM2+7NGbsKuGucBH14Uo=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 97872,
        "virtualPath": "Silk.NET.Shaderc.wasm",
        "name": "Silk.NET.Shaderc.3vlls59ldp.wasm",
        "hash": "sha256-Ef6ZxPdMKAvGfBJds1kLflLjQT/2Ay09qHDQcuNN0iY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 65616,
        "virtualPath": "StbImageSharp.wasm",
        "name": "StbImageSharp.mhexn0148o.wasm",
        "hash": "sha256-ZrHa/suIWvuBxLOJlikipITmKQXwlZhpJQ28/k+elZc=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 18000,
        "virtualPath": "System.Collections.Concurrent.wasm",
        "name": "System.Collections.Concurrent.tywvcgvrye.wasm",
        "hash": "sha256-W8v9LHS/u1mFzVWVVXj/JBbojODt/05IcfQ/I7BjJr0=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 236112,
        "virtualPath": "System.Collections.Immutable.wasm",
        "name": "System.Collections.Immutable.6c9c4uq6v1.wasm",
        "hash": "sha256-RpbOrESotbRoGl0H0zsPUrD5n9B4QAbtGU/6cY6X4Dc=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 15440,
        "virtualPath": "System.Collections.NonGeneric.wasm",
        "name": "System.Collections.NonGeneric.yxoezmmd1g.wasm",
        "hash": "sha256-xjDrnquGEGtlzEjLzdbctQsqG2uKBsRhiQd5xVBAsSg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 11856,
        "virtualPath": "System.Collections.Specialized.wasm",
        "name": "System.Collections.Specialized.wmurnod328.wasm",
        "hash": "sha256-KMWOqkLh71qlsERjy2DLz+7f+Ay072Gi3Uc8JuEStFk=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 57424,
        "virtualPath": "System.Collections.wasm",
        "name": "System.Collections.em1vcvqj64.wasm",
        "hash": "sha256-9uEPjXLjQxd1u6CUTf0eqNIGDDYAKwsUOERBfV7/jKY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 12880,
        "virtualPath": "System.ComponentModel.Primitives.wasm",
        "name": "System.ComponentModel.Primitives.qd0oiqubdb.wasm",
        "hash": "sha256-7rFMRpl9YxJXG6pLHpb+RXe3+qG8vplNDHbP1zgfV2Q=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 128080,
        "virtualPath": "System.ComponentModel.TypeConverter.wasm",
        "name": "System.ComponentModel.TypeConverter.9r4ch7x465.wasm",
        "hash": "sha256-6x8licMSYUX38RNll+/MR7IrGP3l5d7SW4oS8NreuAw=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5200,
        "virtualPath": "System.ComponentModel.wasm",
        "name": "System.ComponentModel.kefomzqhf8.wasm",
        "hash": "sha256-BHo9dBav2xu6pIj88pBQqeTBc1s42NUVVU/qwOtNupM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 21072,
        "virtualPath": "System.Console.wasm",
        "name": "System.Console.ngkxqbf549.wasm",
        "hash": "sha256-13voaHvsGhUdWQrFVYIn2vaHj9HFJ/qXxU/V61uo7nM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 475216,
        "virtualPath": "System.Data.Common.wasm",
        "name": "System.Data.Common.fs94onxb78.wasm",
        "hash": "sha256-j66zSWWGGItc0znJ9PQy08qTu2zcYOxDdSAd0843y7E=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Diagnostics.Debug.wasm",
        "name": "System.Diagnostics.Debug.9m9orqzu1f.wasm",
        "hash": "sha256-sZlRbgG92VMP4VlOpWMqupwSdxr2ZwjvGOds/VruTok=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 31824,
        "virtualPath": "System.Diagnostics.DiagnosticSource.wasm",
        "name": "System.Diagnostics.DiagnosticSource.dub1cm2pj4.wasm",
        "hash": "sha256-ywlcW5DjBlfjSzLbGcd1EnQQHPZft65dQrjNvcRJAbE=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 6736,
        "virtualPath": "System.Diagnostics.Process.wasm",
        "name": "System.Diagnostics.Process.pvzx334yv9.wasm",
        "hash": "sha256-5cKI25u9/KlaaujVaRCvdzcsAOt+rF0GTh1ZGic5Fbw=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Diagnostics.StackTrace.wasm",
        "name": "System.Diagnostics.StackTrace.2c1h64vj9q.wasm",
        "hash": "sha256-AifzlRNjO/kHiWTNB9Lyzd1VKc/ZiNuGdHpPVkniJX4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 9808,
        "virtualPath": "System.Diagnostics.TraceSource.wasm",
        "name": "System.Diagnostics.TraceSource.vnprzao47x.wasm",
        "hash": "sha256-q6VcE+PP+PFN7ExRmOc4bAFBQDAnhqOONHEh7JTcAX0=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 36944,
        "virtualPath": "System.Drawing.Primitives.wasm",
        "name": "System.Drawing.Primitives.47c7jbu022.wasm",
        "hash": "sha256-gBhv9kGY6EEx8Ni9vopJHOmuXC8CGr1owtwj2wsbM4Y=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Drawing.wasm",
        "name": "System.Drawing.hm60chanuw.wasm",
        "hash": "sha256-ifE0Jl84pYN302ycqxS9ZFIuJNEq+ClNq/snIsNYt9k=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 13904,
        "virtualPath": "System.IO.Compression.ZipFile.wasm",
        "name": "System.IO.Compression.ZipFile.4sokx57kn1.wasm",
        "hash": "sha256-dB9DWO7kGrg6+3fLDI13BXxR1MhLDNYCctdDSQHJIbQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 165456,
        "virtualPath": "System.IO.Compression.wasm",
        "name": "System.IO.Compression.hpxgf73jv2.wasm",
        "hash": "sha256-penZlH6PumBr76Xs8d+sDcN8Nqa8q1nLM6mmkk21qX8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 24656,
        "virtualPath": "System.IO.MemoryMappedFiles.wasm",
        "name": "System.IO.MemoryMappedFiles.islw0hmwon.wasm",
        "hash": "sha256-UnqDYp+U/9x+YirNONiabDCHr15ECNDq4dTk5qB4Xb4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5712,
        "virtualPath": "System.IO.Pipelines.wasm",
        "name": "System.IO.Pipelines.b3ldvk867i.wasm",
        "hash": "sha256-+QS6iv9GZUTOhcowOLsE80ufg4lxwptdh1LzVje1kB4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 430160,
        "virtualPath": "System.Linq.Expressions.wasm",
        "name": "System.Linq.Expressions.4oif45txdc.wasm",
        "hash": "sha256-RNTu5hPkiDxYgQ4AydKDHtk6nrNBD+IzWRvFgQPuJhg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 113232,
        "virtualPath": "System.Linq.wasm",
        "name": "System.Linq.140upg7o9k.wasm",
        "hash": "sha256-7zqXmJXwp2Pdv8ReMlfUq0/iMhgnIEj2XUkaq1isaQk=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 15952,
        "virtualPath": "System.Memory.wasm",
        "name": "System.Memory.ye6dcn4px3.wasm",
        "hash": "sha256-RtYgHQMKiEzJV3rryxqrNuQkYI6lRkpDqHrpvGTXonI=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 139856,
        "virtualPath": "System.Net.Http.wasm",
        "name": "System.Net.Http.km75tk07xa.wasm",
        "hash": "sha256-JH2DQbqfGxGTz4WvMY/Dtztotn++5ZbdEFxtKGVOctA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 7248,
        "virtualPath": "System.Net.Primitives.wasm",
        "name": "System.Net.Primitives.to3ex8m9d8.wasm",
        "hash": "sha256-LYulGpl+J6x8NkmaplfSBkEJH1zehqJaU5MEyr7Lwag=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Numerics.Vectors.wasm",
        "name": "System.Numerics.Vectors.4mts5lwb17.wasm",
        "hash": "sha256-7N3PHB4OBhc3JOzA2PEtZdM23fTTR3PcY3msGLi+q68=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 14416,
        "virtualPath": "System.ObjectModel.wasm",
        "name": "System.ObjectModel.cefgl09600.wasm",
        "hash": "sha256-DAltKZIVW2HngwqYoNSFaTFLTUfb5Z56z1ilPKK8gs8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 68176,
        "virtualPath": "System.Private.Uri.wasm",
        "name": "System.Private.Uri.djkdar1v08.wasm",
        "hash": "sha256-x/Dt5eAeolWFl8L2EvdkIAStIvQqqBz4O6GDna7PTQI=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 43088,
        "virtualPath": "System.Private.Xml.Linq.wasm",
        "name": "System.Private.Xml.Linq.66rmu718iu.wasm",
        "hash": "sha256-Dp2mZNwfy6JyHWOhvo/xVDqdksbS6y/tI2J2urljkxo=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 1322576,
        "virtualPath": "System.Private.Xml.wasm",
        "name": "System.Private.Xml.8ci8i1q1h2.wasm",
        "hash": "sha256-KBvTtplLHQqgStc5Ax9k2LfEVTw/7Fh4k/895Dv11Tk=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Reflection.Emit.ILGeneration.wasm",
        "name": "System.Reflection.Emit.ILGeneration.tui1l477xl.wasm",
        "hash": "sha256-tQoo5ZiYJdt6eW1QfH9tcq+GJ6UWYI+WBjkIVSZ8Vn8=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Reflection.Emit.Lightweight.wasm",
        "name": "System.Reflection.Emit.Lightweight.6ce0w738z0.wasm",
        "hash": "sha256-auuOB6NTtoSLKQ5mKtEL8SUcPhGCtib9KjuA6xnpz7w=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5200,
        "virtualPath": "System.Reflection.Emit.wasm",
        "name": "System.Reflection.Emit.ggj4e4xyhc.wasm",
        "hash": "sha256-gCl7M6NyGcYxMzxxD0t5niJUcOkuS7iTvITHDUvxJwY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 97872,
        "virtualPath": "System.Reflection.Metadata.wasm",
        "name": "System.Reflection.Metadata.sub3dci99s.wasm",
        "hash": "sha256-xJunnJ3p6BwS84xW230PbIehBLIuJEsifuqTY+qBJc4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Reflection.Primitives.wasm",
        "name": "System.Reflection.Primitives.iiex3vp0m5.wasm",
        "hash": "sha256-uhYR9VC3kxBJRPKVWkgtu6rBubvLkurNRGrksFjj2UA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Runtime.CompilerServices.Unsafe.wasm",
        "name": "System.Runtime.CompilerServices.Unsafe.jd3kr9c969.wasm",
        "hash": "sha256-Fw1Rq2gbVBkNst9HVlOmtgyGEHQwnl4vSPOxbOu5Nwo=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Runtime.Extensions.wasm",
        "name": "System.Runtime.Extensions.p1rfsunxj9.wasm",
        "hash": "sha256-U0WACjsTQI/lWUGewOmGo0GYZUT0NlZkedjZf5z8AeE=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Runtime.InteropServices.RuntimeInformation.wasm",
        "name": "System.Runtime.InteropServices.RuntimeInformation.sr89uhdxxa.wasm",
        "hash": "sha256-qGbfxiXRlD5p0+RlC1Xwzw3qTtyMacm8NQcECJ9dsSM=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5200,
        "virtualPath": "System.Runtime.InteropServices.wasm",
        "name": "System.Runtime.InteropServices.8rywevamxm.wasm",
        "hash": "sha256-DL5eWkKnIPO/z7SJLOTjo8X/THjvb2/maJ1Z0MjsGhY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Runtime.Intrinsics.wasm",
        "name": "System.Runtime.Intrinsics.dt7novo5tm.wasm",
        "hash": "sha256-r8QYYcGNtJKKrI0Um6fYpcLMuFuBb52G7C1mwVy7SX4=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Runtime.Loader.wasm",
        "name": "System.Runtime.Loader.m0m3wh51xw.wasm",
        "hash": "sha256-ytlZPMI+iyWkWhmmonoEfgwncjZxAjhSQqHI2/lJyLs=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 113744,
        "virtualPath": "System.Runtime.Numerics.wasm",
        "name": "System.Runtime.Numerics.61wzh3i59j.wasm",
        "hash": "sha256-FnYnWiTdLeS0ciZr5XvHXUUpE0MxIe/z/ixgpOIubE0=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 7760,
        "virtualPath": "System.Runtime.Serialization.Formatters.wasm",
        "name": "System.Runtime.Serialization.Formatters.hhl1ce4jyq.wasm",
        "hash": "sha256-BaceMX4zbnJ/IPnfgFBOoqFM6SDqN/H9E25ktQDfuLc=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5712,
        "virtualPath": "System.Runtime.Serialization.Primitives.wasm",
        "name": "System.Runtime.Serialization.Primitives.axeou9wjbw.wasm",
        "hash": "sha256-jsMNMvvS/RBfSwtUH8cuip8lkWiXc1xRuIg+4WtRvmg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 14928,
        "virtualPath": "System.Runtime.wasm",
        "name": "System.Runtime.frwi6cw3cj.wasm",
        "hash": "sha256-pVPEskGOgy3BzgIzLVPBI08a1OVXPQA57GRsrboajZI=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 23632,
        "virtualPath": "System.Security.Cryptography.wasm",
        "name": "System.Security.Cryptography.cebol0uel9.wasm",
        "hash": "sha256-tORvfdF0GVhS/0BpTUxs2o64NS7F8SiOwHVCGMCrDQs=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Text.Encoding.Extensions.wasm",
        "name": "System.Text.Encoding.Extensions.hfs6vjb0sm.wasm",
        "hash": "sha256-k8+8pCmq0Ab7M+7zaAqoeynuhiwCMvvJ58L4zgWM5vY=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 29264,
        "virtualPath": "System.Text.Encodings.Web.wasm",
        "name": "System.Text.Encodings.Web.7qapbv2nvp.wasm",
        "hash": "sha256-j6k+16D+XthlK1OiUBdrFqhTU5CxnIikMiwDFmYEmBQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 459344,
        "virtualPath": "System.Text.Json.wasm",
        "name": "System.Text.Json.14hnalm7j2.wasm",
        "hash": "sha256-YZS6oI4KB/BtH86Xf7YKYUm+V1S1IyONVysadxwEQpA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 268368,
        "virtualPath": "System.Text.RegularExpressions.wasm",
        "name": "System.Text.RegularExpressions.la0nq5zl93.wasm",
        "hash": "sha256-PV9PqGK7HRErTwRirhjTTyvhBIz+C1eSTn49CublX5w=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 19536,
        "virtualPath": "System.Threading.Tasks.Parallel.wasm",
        "name": "System.Threading.Tasks.Parallel.q7ib2amghj.wasm",
        "hash": "sha256-CsX94vc4MAzVNzfKidXUZogqF9w/g/LDSPdGN7F2c2U=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Threading.Thread.wasm",
        "name": "System.Threading.Thread.dnyda5i6dr.wasm",
        "hash": "sha256-V/GikmCBzo2vUk/WTubFblHHZLrkwHVX4tZBOagDfhE=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 5200,
        "virtualPath": "System.Threading.wasm",
        "name": "System.Threading.kdnvwgmseo.wasm",
        "hash": "sha256-GEjNVYjlCsQXZLw8M6/U0OV0M29LUG3lz0+iZjM3spQ=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4176,
        "virtualPath": "System.Xml.Linq.wasm",
        "name": "System.Xml.Linq.534ec4df8d.wasm",
        "hash": "sha256-z0fyOcP8R8aMowHeAE9txTWFJTgfgqBkPaaf9aUNWKg=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.Xml.ReaderWriter.wasm",
        "name": "System.Xml.ReaderWriter.0ok739849t.wasm",
        "hash": "sha256-oHSPVosOumf4JCi0Gm1LmhdspVQZHZna44SsL1SEw3k=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 4688,
        "virtualPath": "System.wasm",
        "name": "System.39daekcuv4.wasm",
        "hash": "sha256-acAtsL5QPwyqiXCwBuouC6GznfXzdKlfi7qBwOaZJyA=",
        "cache": "force-cache"
      },
      {
        "payloadSize": 6224,
        "virtualPath": "netstandard.wasm",
        "name": "netstandard.cllnn0zi1p.wasm",
        "hash": "sha256-EPQCEEkMszVl6q+8wtbeJAdIaQgW3vnAGRuGLgy5kWA=",
        "cache": "force-cache"
      }
    ]
  },
  "debugLevel": 0,
  "globalizationMode": "invariant",
  "runtimeConfig": {
    "runtimeOptions": {
      "configProperties": {
        "Serilog.Capturing.IsStructureValueSupported": false,
        "Microsoft.Extensions.DependencyInjection.VerifyOpenGenericServiceTrimmability": true,
        "System.ComponentModel.DefaultValueAttribute.IsSupported": false,
        "System.ComponentModel.Design.IDesignerHost.IsSupported": false,
        "System.ComponentModel.TypeConverter.EnableUnsafeBinaryFormatterInDesigntimeLicenseContextSerialization": false,
        "System.ComponentModel.TypeDescriptor.IsComObjectDescriptorSupported": false,
        "System.Data.DataSet.XmlSerializationIsSupported": false,
        "System.Diagnostics.Debugger.IsSupported": false,
        "System.Diagnostics.Metrics.Meter.IsSupported": false,
        "System.Diagnostics.Tracing.EventSource.IsSupported": false,
        "System.Globalization.Invariant": true,
        "System.TimeZoneInfo.Invariant": false,
        "System.Globalization.PredefinedCulturesOnly": true,
        "System.Linq.Enumerable.IsSizeOptimized": true,
        "System.Net.Http.EnableActivityPropagation": false,
        "System.Net.Http.WasmEnableStreamingResponse": true,
        "System.Net.SocketsHttpHandler.Http3Support": false,
        "System.Reflection.Metadata.MetadataUpdater.IsSupported": false,
        "System.Resources.ResourceManager.AllowCustomResourceTypes": false,
        "System.Resources.UseSystemResourceKeys": true,
        "System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported": true,
        "System.Runtime.InteropServices.BuiltInComInterop.IsSupported": false,
        "System.Runtime.InteropServices.EnableConsumingManagedCodeFromNativeHosting": false,
        "System.Runtime.InteropServices.EnableCppCLIHostActivation": false,
        "System.Runtime.InteropServices.Marshalling.EnableGeneratedComInterfaceComImportInterop": false,
        "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization": false,
        "System.StartupHookProvider.IsSupported": false,
        "System.Text.Encoding.EnableUnsafeUTF7Encoding": false,
        "System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault": true,
        "System.Threading.Thread.EnableAutoreleasePool": false,
        "System.Diagnostics.StackTrace.IsLineNumberSupported": false,
        "System.Runtime.CompilerServices.RuntimeFeature.IsMultithreadingSupported": false
      }
    }
  }
}/*json-end*/);export{po as default,mo as dotnet,go as exit};
