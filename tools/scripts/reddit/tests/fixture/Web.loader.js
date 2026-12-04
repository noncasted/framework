// A fake loader of a Unity WebGL build with the decompression fallback: the one blob URL devvit-pack.sh replaces.
function load(e){var s=document.createElement("script");s.src=URL.createObjectURL(new Blob([e],{type:"application/javascript"}));document.body.appendChild(s)}
