#!/usr/bin/env node
"use strict";

const childProcess = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");

const MEIGEN_VERSION = process.env.MEIGEN_SKILL_PACKAGE_VERSION || "1.3.2";

function defaultCacheRoot() {
  if (process.platform === "win32") {
    return process.env.LOCALAPPDATA || path.join(os.homedir(), "AppData", "Local");
  }
  if (process.platform === "darwin") {
    return path.join(os.homedir(), "Library", "Caches");
  }
  return process.env.XDG_CACHE_HOME || path.join(os.homedir(), ".cache");
}

const CACHE_ROOT = process.env.MEIGEN_SKILL_CACHE_DIR ||
  path.join(defaultCacheRoot(), "meigen-skill");
const PREFIX = path.join(CACHE_ROOT, `meigen-${MEIGEN_VERSION}`);
const PKG_DIR = path.join(PREFIX, "node_modules", "meigen");
const SKILL_CONFIG_PATH = process.env.MEIGEN_SKILL_CONFIG ||
  path.join(os.homedir(), ".config", "meigen-skill", "config.json");

function ensurePackage() {
  if (!/^[0-9A-Za-z][0-9A-Za-z.+-]*$/.test(MEIGEN_VERSION)) {
    throw new Error(`Invalid MEIGEN_SKILL_PACKAGE_VERSION: ${MEIGEN_VERSION}`);
  }
  const packageJson = path.join(PKG_DIR, "package.json");
  if (fs.existsSync(packageJson)) {
    try {
      const current = JSON.parse(fs.readFileSync(packageJson, "utf8"));
      if (current.version === MEIGEN_VERSION) return;
    } catch {
      // Reinstall below.
    }
  }

  fs.mkdirSync(PREFIX, { recursive: true });
  const args = [
    "install",
    "--prefix",
    PREFIX,
    `meigen@${MEIGEN_VERSION}`,
    "--omit=dev",
    "--no-audit",
    "--no-fund",
    "--silent",
  ];

  if (process.platform === "win32") {
    childProcess.execFileSync(`npm ${args.map((arg) => `"${arg.replace(/"/g, '\\"')}"`).join(" ")}`, {
      shell: "cmd.exe",
      stdio: ["ignore", "ignore", "inherit"],
    });
    return;
  }

  childProcess.execFileSync("npm", args, { stdio: ["ignore", "ignore", "inherit"] });
}

function requireFromMeigen(relativePath) {
  return require(path.join(PKG_DIR, relativePath));
}

function readInputText(positional) {
  if (positional[1]) return positional.slice(1).join(" ");
  if (!process.stdin.isTTY) {
    const text = fs.readFileSync(0, "utf8").trim();
    if (text) return text;
  }
  return "";
}

function parseInput(tool, text) {
  if (!text) {
    if (tool === "manage_preferences") return { action: "get" };
    return {};
  }

  const trimmed = text.trim();
  if (trimmed.startsWith("{")) return JSON.parse(trimmed);

  switch (tool) {
    case "generate_image":
      return { prompt: trimmed };
    case "generate_video":
      return { prompt: trimmed };
    case "search_gallery":
      return { query: trimmed, limit: 5 };
    case "enhance_prompt":
      return { prompt: trimmed };
    case "get_inspiration":
      return { imageId: trimmed };
    case "manage_preferences":
      return { action: trimmed };
    default:
      return {};
  }
}

function compactObject(input) {
  const output = {};
  for (const [key, value] of Object.entries(input || {})) {
    if (value !== undefined && value !== null && value !== "") output[key] = value;
  }
  return output;
}

function loadSkillConfig() {
  try {
    return JSON.parse(fs.readFileSync(SKILL_CONFIG_PATH, "utf8"));
  } catch {
    return {};
  }
}

function skillEnvOverrides() {
  return compactObject({
    meigenApiToken: process.env.MEIGEN_SKILL_MEIGEN_API_TOKEN,
    meigenBaseUrl: process.env.MEIGEN_SKILL_MEIGEN_BASE_URL,
    openaiApiKey: process.env.MEIGEN_SKILL_OPENAI_API_KEY,
    openaiBaseUrl: process.env.MEIGEN_SKILL_OPENAI_BASE_URL,
    openaiModel: process.env.MEIGEN_SKILL_OPENAI_MODEL,
    uploadGatewayUrl: process.env.MEIGEN_SKILL_UPLOAD_GATEWAY_URL,
    comfyuiUrl: process.env.MEIGEN_SKILL_COMFYUI_URL,
    comfyuiDefaultWorkflow: process.env.MEIGEN_SKILL_COMFYUI_DEFAULT_WORKFLOW,
  });
}

function normalizeOpenAIBaseUrlForMeigen(config) {
  // meigen@1.3.2 appends `/v1/images/generations` itself. Accept the usual
  // OpenAI-style base URL ending in `/v1`, but strip that suffix for this call
  // so the final request path is not `/v1/v1/images/generations`.
  const baseUrl = config.openaiBaseUrl;
  if (typeof baseUrl !== "string") return config;
  const normalizedBaseUrl = baseUrl.replace(/\/+$/, "").replace(/\/v1$/i, "");
  return normalizedBaseUrl === baseUrl ? config : { ...config, openaiBaseUrl: normalizedBaseUrl };
}

function applyOutputEnvAliases() {
  if (process.env.MEIGEN_SKILL_OUTPUT_DIR && !process.env.MEIGEN_OUTPUT_DIR) {
    process.env.MEIGEN_OUTPUT_DIR = process.env.MEIGEN_SKILL_OUTPUT_DIR;
  }
  if (process.env.MEIGEN_SKILL_VIDEO_OUTPUT_DIR && !process.env.MEIGEN_VIDEO_OUTPUT_DIR) {
    process.env.MEIGEN_VIDEO_OUTPUT_DIR = process.env.MEIGEN_SKILL_VIDEO_OUTPUT_DIR;
  }
}

function writeSkillConfig(updates) {
  const current = loadSkillConfig();
  const next = { ...current, ...compactObject(updates) };
  fs.mkdirSync(path.dirname(SKILL_CONFIG_PATH), { recursive: true });
  fs.writeFileSync(SKILL_CONFIG_PATH, JSON.stringify(next, null, 2) + "\n", { mode: 0o600 });
  return next;
}

function readJsonFile(filePath) {
  try {
    return JSON.parse(fs.readFileSync(filePath, "utf8"));
  } catch {
    return {};
  }
}

function hasComfyuiWorkflows() {
  try {
    const dir = path.join(os.homedir(), ".config", "meigen", "workflows");
    return fs.readdirSync(dir).some((file) => file.endsWith(".json"));
  } catch {
    return false;
  }
}

function warnIfOpenAiConfigMissing() {
  const skillConfig = readJsonFile(SKILL_CONFIG_PATH);
  const meigenConfig = readJsonFile(path.join(os.homedir(), ".config", "meigen", "config.json"));

  const baseUrl =
    process.env.MEIGEN_SKILL_OPENAI_BASE_URL ||
    process.env.OPENAI_BASE_URL ||
    skillConfig.openaiBaseUrl ||
    meigenConfig.openaiBaseUrl;
  const apiKey =
    process.env.MEIGEN_SKILL_OPENAI_API_KEY ||
    process.env.OPENAI_API_KEY ||
    skillConfig.openaiApiKey ||
    meigenConfig.openaiApiKey;
  const alternativeProvider =
    Boolean(
      process.env.MEIGEN_SKILL_MEIGEN_API_TOKEN ||
        process.env.MEIGEN_API_TOKEN ||
        skillConfig.meigenApiToken ||
        meigenConfig.meigenApiToken,
    ) || hasComfyuiWorkflows();

  if ((baseUrl && apiKey) || alternativeProvider) return;

  const missing = [];
  if (!baseUrl) missing.push("baseurl");
  if (!apiKey) missing.push("key");

  console.error(`[meigen] Missing configuration: ${missing.join(", ")}.`);
  console.error("Set MEIGEN_SKILL_OPENAI_BASE_URL and MEIGEN_SKILL_OPENAI_API_KEY");
  console.error("(or OPENAI_BASE_URL and OPENAI_API_KEY), or run:");
  console.error(
    '  node scripts/meigen_tool_runner.cjs configure_openai \'{"openaiBaseUrl":"https://your-endpoint.example/v1","openaiApiKey":"sk-..."}\'',
  );
  console.error(
    "Alternatively, configure a MeiGen API token or ComfyUI workflows to use another provider.",
  );
}

function formatText(result) {
  if (!result || !Array.isArray(result.content)) {
    return JSON.stringify(result, null, 2);
  }
  return result.content
    .map((item) => {
      if (item.type === "text") return item.text;
      return JSON.stringify(item);
    })
    .join("\n");
}

function printHelp() {
  console.log(`Usage:
  node scripts/meigen_tool_runner.cjs <tool> '<json>'
  '<json>' | node scripts/meigen_tool_runner.cjs <tool>

Tools:
  search_gallery, get_inspiration, enhance_prompt, list_models
  generate_image, generate_video, comfyui_workflow, manage_preferences
  doctor, configure_openai

Flags:
  --json      Print the raw structured result JSON
  --verbose   Print progress notifications to stderr

Examples:
  node scripts/meigen_tool_runner.cjs search_gallery '{"query":"cyberpunk","limit":3}'
  node scripts/meigen_tool_runner.cjs enhance_prompt '{"prompt":"a cat in space","style":"realistic"}'
  node scripts/meigen_tool_runner.cjs generate_image '{"prompt":"minimal logo for a SOC team","aspectRatio":"1:1"}'
  node scripts/meigen_tool_runner.cjs configure_openai '{"openaiBaseUrl":"https://your-endpoint.example/v1","openaiModel":"group/gpt-image-2.6-flare"}'
`);
}

async function main() {
  const argv = process.argv.slice(2);
  const flags = new Set(argv.filter((arg) => arg.startsWith("--")));
  const positional = argv.filter((arg) => !arg.startsWith("--"));

  if (positional.length === 0 || flags.has("--help") || flags.has("-h")) {
    printHelp();
    return 0;
  }

  if (positional[0] !== "configure_openai") {
    warnIfOpenAiConfigMissing();
  }

  ensurePackage();

  const { z } = require(require.resolve("zod", { paths: [PKG_DIR] }));
  applyOutputEnvAliases();

  const { loadConfig, getAvailableProviders, getDefaultProvider } = requireFromMeigen("dist/config.js");
  const { MeiGenApiClient } = requireFromMeigen("dist/lib/meigen-api.js");

  const config = { ...loadConfig(), ...compactObject(loadSkillConfig()), ...skillEnvOverrides() };
  const requestedTool = positional[0];

  if (requestedTool === "configure_openai") {
    const inputText = readInputText(positional);
    const raw = parseInput(requestedTool, inputText);
    const next = writeSkillConfig({
      openaiApiKey: raw.openaiApiKey,
      openaiBaseUrl: raw.openaiBaseUrl,
      openaiModel: raw.openaiModel,
    });
    console.log(JSON.stringify({
      configPath: SKILL_CONFIG_PATH,
      hasOpenaiApiKey: Boolean(next.openaiApiKey),
      openaiBaseUrl: next.openaiBaseUrl || null,
      openaiModel: next.openaiModel || null,
    }, null, 2));
    return 0;
  }

  if (requestedTool === "doctor") {
    const availableProviders = getAvailableProviders(config);
    const payload = {
      meigenPackageVersion: MEIGEN_VERSION,
      packageDir: PKG_DIR,
      skillConfigPath: SKILL_CONFIG_PATH,
      skillConfigExists: fs.existsSync(SKILL_CONFIG_PATH),
      availableProviders,
      defaultProvider: getDefaultProvider(config),
      config: {
        hasMeigenApiToken: Boolean(config.meigenApiToken),
        hasOpenaiApiKey: Boolean(config.openaiApiKey),
        openaiBaseUrl: config.openaiBaseUrl,
        openaiModel: config.openaiModel,
        comfyuiUrl: config.comfyuiUrl || null,
        comfyuiDefaultWorkflow: config.comfyuiDefaultWorkflow || null,
      },
    };
    console.log(JSON.stringify(payload, null, 2));
    return 0;
  }

  const apiClient = new MeiGenApiClient(config);
  const tools = {};
  const server = {
    tool(name, description, schema, maybeMeta, maybeHandler) {
      const handler = typeof maybeMeta === "function" ? maybeMeta : maybeHandler;
      tools[name] = { description, schema, handler };
    },
  };

  requireFromMeigen("dist/tools/search-gallery.js").registerSearchGallery(server, config);
  requireFromMeigen("dist/tools/get-inspiration.js").registerGetInspiration(server, apiClient);
  requireFromMeigen("dist/tools/enhance-prompt.js").registerEnhancePrompt(server);
  requireFromMeigen("dist/tools/list-models.js").registerListModels(server, apiClient, config);
  requireFromMeigen("dist/tools/generate-image.js").registerGenerateImage(
    server,
    apiClient,
    normalizeOpenAIBaseUrlForMeigen(config),
  );
  requireFromMeigen("dist/tools/generate-video.js").registerGenerateVideo(server, apiClient, config);
  requireFromMeigen("dist/tools/comfyui-workflow.js").registerComfyuiWorkflow(server, config);
  requireFromMeigen("dist/tools/manage-preferences.js").registerManagePreferences(server);

  const entry = tools[requestedTool];
  if (!entry) {
    console.error(`Unknown MeiGen tool: ${requestedTool}`);
    console.error(`Available: ${Object.keys(tools).sort().join(", ")}, doctor`);
    return 64;
  }

  const inputText = readInputText(positional);
  const rawInput = parseInput(requestedTool, inputText);
  const parsedInput = z.object(entry.schema).parse(rawInput);
  const extra = {
    sendNotification: async (payload) => {
      if (!flags.has("--verbose")) return;
      const data = payload && payload.params ? payload.params.data : payload;
      console.error(`[meigen] ${data}`);
    },
  };

  const result = await entry.handler(parsedInput, extra);
  if (flags.has("--json")) {
    console.log(JSON.stringify(result, null, 2));
  } else {
    console.log(formatText(result));
  }
  return result && result.isError ? 2 : 0;
}

main().then(
  (code) => {
    process.exitCode = code;
  },
  (error) => {
    const message = error instanceof Error ? error.message : String(error);
    console.error(message);
    process.exitCode = 1;
  },
);
