import subprocess
import unittest

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from strip_telemetry import strip_telemetry


class StripTelemetryTests(unittest.TestCase):
    html = """<script data-telemetry-crash>
        function duplicate(entry) {const seen = {};if (seen[entry.message]) return true;return false;}
        function boot(messageText, category) {return {category: category || 'BootCrash'}}"""
    glue = b"""function receive(instance){wasmExports=instance.exports;}
        function runtime(messageText,category){
            var errorCategory=category||"BrowserCrash";return errorCategory;
        }"""
    wasm = "deaf" * 8

    def test_only_first_unreachable_with_nonzero_marker_is_attributed(self):
        html, glue = strip_telemetry(self.html, self.glue, self.wasm)
        js = "const window = {}, assert = require('node:assert/strict');let wasmExports;\n"
        js += html.split(">", 1)[1] + glue.decode()
        js += """
            assert.equal(boot("loader failed").category,"BootCrash");
            const marker = new WebAssembly.Global({value:"i32",mutable:true}, 0);
            receive({exports:{__cold_id:marker}});
            assert.equal(runtime("unreachable"),"BrowserCrash");
            marker.value = 12788;
            assert.equal(runtime("WebGL context lost","WebGLContextLost"),"WebGLContextLost");
            assert.equal(runtime("RuntimeError: unreachable"),"WasmStrip.Build_"+process.argv[1]+".Function_12788");
            assert.equal(runtime("unreachable"),"BrowserCrash");
            window.webglStrip.reported = false;
            const first = boot("Unreachable code should not be executed");
            assert.equal(first.category,"WasmStrip.Build_"+process.argv[1]+".Function_12788");
            const frame = "wasm-function[508]:0x41618";
            assert.equal(duplicate({...first,message:"Uncaught RuntimeError: unreachable",stack:"at "+frame}),false);
            assert.equal(duplicate({category:"BootCrash",message:"RuntimeError: unreachable at "+frame}),true);
            assert.equal(duplicate({category:"BootCrash",message:"unreachable at "+frame+"a"}),false);
            assert.equal(duplicate({category:"BootCrash",message:"unreachable"}),false);
            assert.equal(duplicate({category:"BootCrash",message:"other failure at "+frame}),false);
            // Safari formats WASM frames as N@wasm-function[N] without a hex offset.
            window.webglStrip.reported = false;
            window.webglStrip.bootFrame = null;
            const safariFirst = boot("Unreachable code should not be executed");
            assert.equal(duplicate({...safariFirst,message:"Unreachable code should not be executed",stack:"43326@wasm-function[43326]\\n894@wasm-function[894]"}),false);
            assert.equal(duplicate({category:"BootCrash",message:"RuntimeError: Unreachable code should not be executed\\n43326@wasm-function[43326]"}),true);
        """
        subprocess.run(["node", "-e", js, self.wasm], check=True)

    def test_unrecognized_glue_and_duplicate_patches_are_rejected(self):
        for html, glue in [(self.html, b""), ("", self.glue), strip_telemetry(self.html, self.glue, self.wasm)]:
            with self.assertRaises(ValueError):
                strip_telemetry(html, glue, self.wasm)

    def test_framework_can_receive_instance_without_template_or_loader(self):
        _, glue = strip_telemetry(self.html, self.glue, self.wasm)
        js = "const window = {}, assert = require('node:assert/strict');let wasmExports;\n"
        js += glue.decode() + """
            receive({exports:{__cold_id:{value:379}}});
            assert.equal(runtime('unreachable'), 'WasmStrip.Build_'+process.argv[1]+'.Function_379');
        """
        subprocess.run(["node", "-e", js, self.wasm], check=True)
