#!/usr/bin/env node
import fs from 'fs';
import os from 'os';
import path from 'path';
import crypto from 'crypto';
import { fileURLToPath } from 'url';
import { execFile } from 'child_process';
import { promisify } from 'util';
import { McpStdioServer } from './lib/mcp-stdio.mjs';

const execFileAsync = promisify(execFile);
const __dirname = path.dirname(fileURLToPath(import.meta.url));

function resolveSolidWorksDir() {
  if (process.env.SOLIDWORKS_DIR) return process.env.SOLIDWORKS_DIR;
  const candidates = [
    'C:\\Program Files\\SOLIDWORKS Corp\\SOLIDWORKS',
    'D:\\SOLIDWORKS Corp\\SOLIDWORKS',
    'E:\\SOLIDWORKS Corp\\SOLIDWORKS'
  ];
  for (const dir of candidates) {
    if (fs.existsSync(path.join(dir, 'SLDWORKS.exe'))) return dir;
  }
  return candidates[0];
}

const SOLIDWORKS_DIR = resolveSolidWorksDir();
const SOLIDWORKS_EXE = process.env.SOLIDWORKS_EXE || path.join(SOLIDWORKS_DIR, 'SLDWORKS.exe');
const SW_COM_SCRIPT = path.join(__dirname, 'scripts', 'sw_com.ps1');
const TEMP_DIR = path.join(os.tmpdir(), 'solidworks-mcp-bridge');

fs.mkdirSync(TEMP_DIR, { recursive: true });

async function runSwCom(payload, timeoutMs = 45000) {
  const reqId = crypto.randomBytes(6).toString('hex');
  const reqFile = path.join(TEMP_DIR, `req_${reqId}.json`);
  fs.writeFileSync(reqFile, JSON.stringify(payload), 'utf8');

  try {
    const { stdout, stderr } = await execFileAsync(
      'powershell.exe',
      [
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', SW_COM_SCRIPT,
        '-RequestPath', reqFile
      ],
      {
        timeout: timeoutMs,
        maxBuffer: 10 * 1024 * 1024,
        env: { ...process.env, SOLIDWORKS_DIR, SOLIDWORKS_EXE }
      }
    );

    const lines = stdout.trim().split(/\r?\n/).filter(Boolean);
    const lastLine = lines[lines.length - 1] || '';
    if (!lastLine) {
      throw new Error(`SOLIDWORKS COM bridge returned empty output. stderr=${stderr || '(empty)'}`);
    }

    let parsed;
    try {
      parsed = JSON.parse(lastLine);
    } catch {
      throw new Error(`Failed to parse SOLIDWORKS COM JSON response: ${lastLine}`);
    }

    if (parsed.ok === false) {
      throw new Error(parsed.error || 'SOLIDWORKS COM operation failed.');
    }
    return parsed;
  } finally {
    try {
      if (fs.existsSync(reqFile)) fs.unlinkSync(reqFile);
    } catch {
      // ignore cleanup errors
    }
  }
}

const server = new McpStdioServer({
  name: 'solidworks-2025-mcp',
  version: '1.0.0',
  instructions:
    'SOLIDWORKS 2025 MCP server powered by early-bound C# .NET Primary Interop Assemblies (SolidWorks.Interop.sldworks.dll). ' +
    'All user-facing linear dimensions use millimeters (mm) and angles use degrees (deg); internal SI conversions (meters/radians) are handled automatically. ' +
    'Supports opening .SLDPRT/.SLDASM/.SLDDRW, importing neutral .STEP/.STP/.IGES/.STL models, parametric feature creation, dimension editing, and running both VBA (.swp) macros and native C# (.cs) SOLIDWORKS API modeling scripts.'
});

// 1. solidworks_status
server.registerTool({
  name: 'solidworks_status',
  description: 'Check SOLIDWORKS 2025 installation path, running process, live COM connection, revision, open document count, and active document details.',
  inputSchema: { type: 'object', properties: {} },
  handler: async () => {
    const exeExists = fs.existsSync(SOLIDWORKS_EXE);
    const tlbPath = path.join(SOLIDWORKS_DIR, 'sldworks.tlb');
    let comStatus;
    try {
      comStatus = await runSwCom({ action: 'STATUS' }, 15000);
    } catch (err) {
      comStatus = { ok: false, comConnected: false, error: err.message };
    }
    return {
      installDir: SOLIDWORKS_DIR,
      executable: SOLIDWORKS_EXE,
      exeExists,
      typeLibraryExists: fs.existsSync(tlbPath),
      comScript: SW_COM_SCRIPT,
      ...comStatus
    };
  }
});

// 2. launch_solidworks
server.registerTool({
  name: 'launch_solidworks',
  description: 'Launch SOLIDWORKS 2025 (SLDWORKS.exe) if not already running and wait until COM automation is ready.',
  inputSchema: {
    type: 'object',
    properties: {
      waitSeconds: {
        type: 'number',
        description: 'Seconds to wait for SOLIDWORKS COM readiness (default: 35)'
      }
    }
  },
  handler: async ({ waitSeconds = 35 }) => {
    if (!fs.existsSync(SOLIDWORKS_EXE)) {
      throw new Error(`SOLIDWORKS executable not found at: ${SOLIDWORKS_EXE}`);
    }
    return await runSwCom(
      { action: 'LAUNCH', exePath: SOLIDWORKS_EXE, waitSeconds },
      (waitSeconds + 20) * 1000
    );
  }
});

// 3. list_cad_files (offline filesystem scan)
server.registerTool({
  name: 'list_cad_files',
  description: 'Recursively scan a directory for SOLIDWORKS & neutral 3D CAD files (.SLDPRT, .SLDASM, .SLDDRW, .STEP, .STP, .STL, .IGES, .DXF, .swp, .cs). Works offline without SOLIDWORKS open.',
  inputSchema: {
    type: 'object',
    properties: {
      directory: { type: 'string', description: 'Absolute directory path to scan' },
      maxDepth: { type: 'number', description: 'Maximum recursion depth (default: 4)' }
    },
    required: ['directory']
  },
  handler: async ({ directory, maxDepth = 4 }) => {
    if (!fs.existsSync(directory)) {
      throw new Error(`Directory not found: ${directory}`);
    }
    const exts = new Set([
      '.sldprt', '.sldasm', '.slddrw', '.step', '.stp',
      '.stl', '.iges', '.igs', '.x_t', '.x_b', '.dxf', '.dwg', '.swp'
    ]);
    const results = [];
    function walk(dir, depth) {
      if (depth > maxDepth) return;
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) {
          if (!['.git', 'node_modules'].includes(entry.name)) walk(full, depth + 1);
        } else {
          const ext = path.extname(entry.name).toLowerCase();
          if (exts.has(ext)) {
            const st = fs.statSync(full);
            results.push({ path: full, name: entry.name, ext, sizeBytes: st.size });
          }
        }
      }
    }
    walk(directory, 0);
    return { directory, count: results.length, files: results };
  }
});

// 4. open_cad_document (native + STEP/IGES import)
server.registerTool({
  name: 'open_cad_document',
  description: 'Open a native SOLIDWORKS file (.SLDPRT, .SLDASM, .SLDDRW) or import a neutral 3D file (.STEP, .STP, .IGES, .STL, .X_T) into SOLIDWORKS 2025.',
  inputSchema: {
    type: 'object',
    properties: {
      filePath: { type: 'string', description: 'Absolute path to the CAD or STEP file' },
      readOnly: { type: 'boolean', description: 'Open native SOLIDWORKS document in read-only mode (default: false)' },
      autoStart: { type: 'boolean', description: 'Automatically start SOLIDWORKS via COM if not running (default: false)' }
    },
    required: ['filePath']
  },
  handler: async ({ filePath, readOnly = false, autoStart = false }) => {
    return await runSwCom({ action: 'OPEN_DOC', filePath, readOnly, autoStart }, 60000);
  }
});

// 5. new_document
server.registerTool({
  name: 'new_document',
  description: 'Create a new empty SOLIDWORKS Part, Assembly, or Drawing document using the configured default template.',
  inputSchema: {
    type: 'object',
    properties: {
      docType: {
        type: 'string',
        enum: ['PART', 'ASSEMBLY', 'DRAWING'],
        description: 'Document type to create (default: PART)'
      },
      templatePath: {
        type: 'string',
        description: 'Optional explicit path to .prtdot / .asmdot / .drwdot template'
      },
      autoStart: { type: 'boolean', description: 'Start SOLIDWORKS automatically if not running (default: false)' }
    }
  },
  handler: async ({ docType = 'PART', templatePath = '', autoStart = false }) => {
    return await runSwCom({ action: 'NEW_DOCUMENT', docType, templatePath, autoStart }, 45000);
  }
});

// 6. get_active_model_info
server.registerTool({
  name: 'get_active_model_info',
  description: 'Inspect the currently active SOLIDWORKS document: title, path, type, configurations, 3D bounding box (mm), mass properties (mass/volume/surface area/CoM), and feature tree.',
  inputSchema: {
    type: 'object',
    properties: {
      maxFeatures: { type: 'number', description: 'Maximum feature tree items to return (default: 100)' }
    }
  },
  handler: async ({ maxFeatures = 100 }) => {
    return await runSwCom({ action: 'GET_MODEL_INFO', maxFeatures }, 30000);
  }
});

// 7. list_dimensions
server.registerTool({
  name: 'list_dimensions',
  description: 'List all driving/display dimensions in the active SOLIDWORKS part or assembly (returns FullName like D1@Sketch1, value in mm/deg, and feature name).',
  inputSchema: { type: 'object', properties: {} },
  handler: async () => {
    return await runSwCom({ action: 'LIST_DIMENSIONS' }, 30000);
  }
});

// 8. set_dimension
server.registerTool({
  name: 'set_dimension',
  description: 'Update a parametric dimension by its FullName (e.g. D1@Sketch1 or D1@Boss-Extrude1) and rebuild the active SOLIDWORKS model.',
  inputSchema: {
    type: 'object',
    properties: {
      dimensionName: { type: 'string', description: 'Exact dimension FullName from list_dimensions (e.g. D1@Sketch1)' },
      value: { type: 'number', description: 'New numeric value in the specified unit' },
      unit: {
        type: 'string',
        enum: ['mm', 'm', 'deg', 'rad'],
        description: 'Unit of the supplied value (default: mm)'
      }
    },
    required: ['dimensionName', 'value']
  },
  handler: async ({ dimensionName, value, unit = 'mm' }) => {
    return await runSwCom({ action: 'SET_DIMENSION', dimensionName, value, unit }, 30000);
  }
});

// 9. create_box_part
server.registerTool({
  name: 'create_box_part',
  description: 'Parametrically create a new 3D rectangular block/plate/enclosure base part in SOLIDWORKS (width x height x depth in mm) and optionally save it.',
  inputSchema: {
    type: 'object',
    properties: {
      width_mm: { type: 'number', description: 'Rectangle width (X) in millimeters' },
      height_mm: { type: 'number', description: 'Rectangle height (Y) in millimeters' },
      depth_mm: { type: 'number', description: 'Extrusion depth (Z thickness) in millimeters' },
      plane: {
        type: 'string',
        enum: ['front', 'top', 'right'],
        description: 'Reference sketch plane (default: top; language-independent)'
      },
      savePath: { type: 'string', description: 'Optional .SLDPRT path to immediately save the new part' },
      autoStart: { type: 'boolean', description: 'Start SOLIDWORKS automatically if not running (default: false)' }
    },
    required: ['width_mm', 'height_mm', 'depth_mm']
  },
  handler: async ({ width_mm, height_mm, depth_mm, plane = 'top', savePath = '', autoStart = false }) => {
    return await runSwCom(
      { action: 'CREATE_BOX_PART', width_mm, height_mm, depth_mm, plane, savePath, autoStart },
      45000
    );
  }
});

// 10. create_cylinder_part
server.registerTool({
  name: 'create_cylinder_part',
  description: 'Parametrically create a new 3D solid cylinder or hollow standoff/tube part in SOLIDWORKS (dimensions in mm) and optionally save it.',
  inputSchema: {
    type: 'object',
    properties: {
      outer_diameter_mm: { type: 'number', description: 'Outer diameter in millimeters' },
      height_mm: { type: 'number', description: 'Extrusion height in millimeters' },
      inner_diameter_mm: { type: 'number', description: 'Optional inner bore diameter in millimeters (0 for solid cylinder)' },
      plane: {
        type: 'string',
        enum: ['front', 'top', 'right'],
        description: 'Reference sketch plane (default: top)'
      },
      savePath: { type: 'string', description: 'Optional .SLDPRT path to immediately save the new part' },
      autoStart: { type: 'boolean', description: 'Start SOLIDWORKS automatically if not running (default: false)' }
    },
    required: ['outer_diameter_mm', 'height_mm']
  },
  handler: async ({ outer_diameter_mm, height_mm, inner_diameter_mm = 0, plane = 'top', savePath = '', autoStart = false }) => {
    return await runSwCom(
      { action: 'CREATE_CYLINDER_PART', outer_diameter_mm, inner_diameter_mm, height_mm, plane, savePath, autoStart },
      45000
    );
  }
});

// 11. export_model
server.registerTool({
  name: 'export_model',
  description: 'Export the active SOLIDWORKS document to STEP (.step/.stp), STL (.stl), IGES (.igs), DXF/DWG, PDF, Parasolid (.x_t), or viewport screenshot (.png/.bmp).',
  inputSchema: {
    type: 'object',
    properties: {
      outputPath: { type: 'string', description: 'Absolute output file path with target extension (.step, .stl, .igs, .pdf, .png, .bmp, etc.)' },
      width: { type: 'number', description: 'Image width in pixels for .png/.bmp screenshots (default: 1920)' },
      height: { type: 'number', description: 'Image height in pixels for .png/.bmp screenshots (default: 1080)' }
    },
    required: ['outputPath']
  },
  handler: async ({ outputPath, width = 1920, height = 1080 }) => {
    return await runSwCom({ action: 'EXPORT_MODEL', outputPath, width, height }, 60000);
  }
});

// 12. list_assembly_components
server.registerTool({
  name: 'list_assembly_components',
  description: 'List all components (parts and sub-assemblies) in the currently active SOLIDWORKS Assembly (.SLDASM), including file paths, configurations, and suppression states.',
  inputSchema: {
    type: 'object',
    properties: {
      topLevelOnly: { type: 'boolean', description: 'If true, only return top-level components (default: false)' }
    }
  },
  handler: async ({ topLevelOnly = false }) => {
    return await runSwCom({ action: 'LIST_ASSEMBLY_COMPONENTS', topLevelOnly }, 30000);
  }
});

// 13. save_document
server.registerTool({
  name: 'save_document',
  description: 'Rebuild (optional) and save the active SOLIDWORKS document, or save a copy to a new file path.',
  inputSchema: {
    type: 'object',
    properties: {
      saveAsPath: { type: 'string', description: 'Optional new path to Save As (leave empty to save in place)' },
      rebuildFirst: { type: 'boolean', description: 'Run EditRebuild3 before saving (default: true)' }
    }
  },
  handler: async ({ saveAsPath = '', rebuildFirst = true }) => {
    return await runSwCom({ action: 'SAVE_DOC', saveAsPath, rebuildFirst }, 30000);
  }
});

// 14. run_macro
server.registerTool({
  name: 'run_macro',
  description: 'Run a SOLIDWORKS VBA/VSTA macro (.swp, .swb, .dll) OR dynamically compile and execute a native C# (.cs) SOLIDWORKS API modeling script inside the active SOLIDWORKS 2025 session.',
  inputSchema: {
    type: 'object',
    properties: {
      macroPath: { type: 'string', description: 'Absolute path to a .swp / .swb / .dll macro OR a .cs C# SOLIDWORKS API script' },
      moduleName: { type: 'string', description: 'VBA module name (e.g. Module1) OR full C# class name (e.g. PowerBankDfmCad.InjectionDraftPowerBankBuilder)' },
      procName: { type: 'string', description: 'VBA procedure name (e.g. main) OR static C# method accepting ISldWorks (e.g. Build)' }
    },
    required: ['macroPath', 'moduleName', 'procName']
  },
  handler: async ({ macroPath, moduleName, procName }) => {
    return await runSwCom({ action: 'RUN_MACRO', macroPath, moduleName, procName }, 90000);
  }
});

// Resource: solidworks://status
server.registerResource({
  uri: 'solidworks://status',
  name: 'SOLIDWORKS 2025 Status',
  description: 'Live status of SOLIDWORKS 2025 installation, process, COM connection, and active model.',
  mimeType: 'application/json',
  handler: async () => {
    const tool = server.tools.get('solidworks_status');
    return await tool.handler({});
  }
});

server.start();
