function getBrowserName(userAgent) {
    if (!userAgent) {
        return "";
    }

    const checks = [
        ["Edg/", "Edge"],
        ["OPR/", "Opera"],
        ["Chrome/", "Chrome"],
        ["Firefox/", "Firefox"],
        ["Safari/", "Safari"]
    ];

    for (const [token, name] of checks) {
        const index = userAgent.indexOf(token);
        if (index >= 0) {
            const version = userAgent.slice(index + token.length).split(/[ )]/)[0];
            return { name, version };
        }
    }

    return { name: "Browser", version: "" };
}

export function getClientEnvironment() {
    const nav = window.navigator ?? {};
    const userAgent = nav.userAgent ?? "";
    const platform = nav.userAgentData?.platform ?? nav.platform ?? "";
    const browser = getBrowserName(userAgent);

    let gpuVendor = "";
    let gpuRenderer = "";
    let webGlSupported = false;

    try {
        const canvas = document.createElement("canvas");
        const gl = canvas.getContext("webgl") || canvas.getContext("experimental-webgl");

        if (gl) {
            webGlSupported = true;

            const debugInfo = gl.getExtension("WEBGL_debug_renderer_info");
            if (debugInfo) {
                gpuVendor = gl.getParameter(debugInfo.UNMASKED_VENDOR_WEBGL) || "";
                gpuRenderer = gl.getParameter(debugInfo.UNMASKED_RENDERER_WEBGL) || "";
            } else {
                gpuVendor = gl.getParameter(gl.VENDOR) || "";
                gpuRenderer = gl.getParameter(gl.RENDERER) || "";
            }
        }
    } catch {
        webGlSupported = false;
    }

    return {
        platform,
        userAgent,
        browserName: browser.name,
        browserVersion: browser.version,
        gpuVendor,
        gpuRenderer,
        webGlSupported,
        maxTouchPoints: nav.maxTouchPoints ?? 0,
        viewportWidth: window.innerWidth || 0,
        viewportHeight: window.innerHeight || 0
    };
}

export function scrollToElement(element) {
    element?.scrollIntoView({
        block: "end",
        inline: "nearest"
    });
}

let activeAudio = null;
let activeAudioResolve = null;

export function playAudio(base64, contentType) {
    if (!base64) {
        return false;
    }

    void playAudioAndWait(base64, contentType);
    return true;
}

export function playAudioAndWait(base64, contentType) {
    return new Promise(resolve => {
        stopAudio();
        if (!base64) {
            resolve(0);
            return;
        }

        const audio = new Audio(`data:${contentType || "audio/wav"};base64,${base64}`);
        activeAudio = audio;
        activeAudioResolve = resolve;
        const finish = () => {
            if (activeAudio === audio) {
                activeAudio = null;
                activeAudioResolve = null;
            }
            resolve(Math.round((audio.duration || 0) * 1000));
        };
        audio.onended = finish;
        audio.onerror = finish;
        audio.play().catch(finish);
    });
}

export function stopAudio() {
    if (activeAudio) {
        try {
            activeAudio.pause();
            activeAudio.currentTime = 0;
        } catch (error) {
        }
        activeAudio = null;
    }
    if (activeAudioResolve) {
        const resolve = activeAudioResolve;
        activeAudioResolve = null;
        resolve(0);
    }
}

let voiceCapture = null;

export async function startVoiceCapture(dotNetRef, maxSeconds) {
    if (voiceCapture) {
        return false;
    }

    if (!navigator.mediaDevices?.getUserMedia || typeof MediaRecorder === "undefined") {
        await dotNetRef.invokeMethodAsync("VoiceCaptureFailed", "Microfone indisponivel neste navegador.");
        return false;
    }

    let stream;
    try {
        stream = await navigator.mediaDevices.getUserMedia({
            audio: {
                channelCount: 1,
                echoCancellation: true,
                noiseSuppression: true
            }
        });
    } catch (error) {
        await dotNetRef.invokeMethodAsync(
            "VoiceCaptureFailed",
            error?.message || "Permissao de microfone negada.");
        return false;
    }

    const recorder = new MediaRecorder(stream);
    const chunks = [];
    recorder.ondataavailable = event => {
        if (event.data && event.data.size > 0) {
            chunks.push(event.data);
        }
    };
    const stopped = new Promise(resolve => {
        recorder.onstop = resolve;
    });

    voiceCapture = { stream, recorder, chunks, stopped, dotNetRef, timer: 0 };
    recorder.start();
    const duration = Math.max(1, Number(maxSeconds) || 60);
    voiceCapture.timer = setTimeout(() => {
        stopVoiceCapture();
    }, duration * 1000);
    return true;
}

export async function stopVoiceCapture() {
    const capture = voiceCapture;
    if (!capture) {
        return false;
    }

    clearTimeout(capture.timer);
    if (capture.recorder.state !== "inactive") {
        capture.recorder.stop();
    }
    await capture.stopped;
    capture.stream.getTracks().forEach(track => track.stop());
    voiceCapture = null;

    try {
        const blob = new Blob(capture.chunks, {
            type: capture.recorder.mimeType || "audio/webm"
        });
        const wav = await blobToWav(blob);
        const bytes = new Uint8Array(wav);
        const chunkSize = 12 * 1024;
        for (let offset = 0; offset < bytes.length; offset += chunkSize) {
            const chunk = bytes.subarray(offset, offset + chunkSize);
            await capture.dotNetRef.invokeMethodAsync(
                "AppendVoiceChunk",
                bytesToBase64(chunk));
        }
        await capture.dotNetRef.invokeMethodAsync("CompleteVoiceCapture");
    } catch (error) {
        await capture.dotNetRef.invokeMethodAsync(
            "VoiceCaptureFailed",
            error?.message || "Falha ao processar o audio.");
    }
    return true;
}

export function cancelVoiceCapture() {
    const capture = voiceCapture;
    if (!capture) {
        return false;
    }

    clearTimeout(capture.timer);
    if (capture.recorder.state !== "inactive") {
        capture.recorder.stop();
    }
    capture.stream.getTracks().forEach(track => track.stop());
    voiceCapture = null;
    return true;
}

async function blobToWav(blob) {
    const encoded = await blob.arrayBuffer();
    const AudioContextType = window.AudioContext || window.webkitAudioContext;
    const context = new AudioContextType();
    const decoded = await context.decodeAudioData(encoded.slice(0));
    const sampleRate = 16000;
    const frameCount = Math.ceil(decoded.duration * sampleRate);
    const offline = new OfflineAudioContext(1, frameCount, sampleRate);
    const source = offline.createBufferSource();
    source.buffer = decoded;
    source.connect(offline.destination);
    source.start();
    const rendered = await offline.startRendering();
    await context.close();

    const samples = rendered.getChannelData(0);
    const buffer = new ArrayBuffer(44 + samples.length * 2);
    const view = new DataView(buffer);
    writeAscii(view, 0, "RIFF");
    view.setUint32(4, 36 + samples.length * 2, true);
    writeAscii(view, 8, "WAVE");
    writeAscii(view, 12, "fmt ");
    view.setUint32(16, 16, true);
    view.setUint16(20, 1, true);
    view.setUint16(22, 1, true);
    view.setUint32(24, sampleRate, true);
    view.setUint32(28, sampleRate * 2, true);
    view.setUint16(32, 2, true);
    view.setUint16(34, 16, true);
    writeAscii(view, 36, "data");
    view.setUint32(40, samples.length * 2, true);
    for (let index = 0; index < samples.length; index += 1) {
        const sample = Math.max(-1, Math.min(1, samples[index]));
        view.setInt16(44 + index * 2, sample < 0 ? sample * 0x8000 : sample * 0x7fff, true);
    }
    return buffer;
}

function writeAscii(view, offset, text) {
    for (let index = 0; index < text.length; index += 1) {
        view.setUint8(offset + index, text.charCodeAt(index));
    }
}

function bytesToBase64(bytes) {
    let binary = "";
    const chunkSize = 0x8000;
    for (let offset = 0; offset < bytes.length; offset += chunkSize) {
        binary += String.fromCharCode(...bytes.subarray(offset, offset + chunkSize));
    }
    return btoa(binary);
}
