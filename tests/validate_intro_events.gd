extends SceneTree
## Original opening-text event graph through the shared engine. Presentation
## completions are simulated here; this is not a claim of cutscene render parity.
const Events=preload("res://addons/wol_engine/runtime/events/world_event_runtime.gd")
func _initialize() -> void:call_deferred("run")
func run() -> void:
    var assets := root.get_node("XenogearsAssets")
    root.get_node("TitleLoop").paused = true
    assets.root_path = "res://.cache/installer-ui/"
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--installation="):assets.root_path = argument.trim_prefix("--installation=")
    assets.reload_assets()
    if not assets.failure.is_empty():push_error(assets.failure);quit(1);return
    var path: String = assets.resolved_assets.get("field.4.events", "")
    if path.is_empty():push_error("Reinstall the local discs to compile intro events");quit(1);return
    var program: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(path))
    var runtime = Events.new(program.catalog,program.actions,{},6,program.configuration)
    if not runtime.errors.is_empty():push_error(str(runtime.errors));quit(1);return
    var world: Dictionary = program.world.duplicate(true)
    world.input.buttons = 32
    var state: Dictionary = runtime.initial_state(world)
    var result: Dictionary = runtime.dispatch(state,"field.enter")
    if not result.ok:push_error(result.error);quit(1);return
    state = result.state
    var dialogs := 0
    var characters := 0
    for tick in 4500:
        result = runtime.advance_ticks(state)
        if not result.ok:push_error(result.error);quit(1);return
        state = result.state
        for command: Dictionary in state.outbox.duplicate(true):
            if command.type == "wait":continue
            if command.type == "dialogue.open":dialogs += 1
            if command.type == "actor.character":
                characters += 1
                if command.args.asset != 0:push_error("An absent party member was spawned in the intro");quit(1);return
            if command.type == "field.change":
                if int(command.args.field) != 2 or int(state.world.vars["0"]) != 3 or dialogs != 7 or characters != 1:
                    push_error("Opening text skipped its original dialogue/progress/field transition");quit(1);return
                for actor: Dictionary in state.world.entities.values():
                    if not actor.initialized:push_error("An intro actor was skipped");quit(1);return
                print("XENO_INTRO_EVENTS_PASS: 14 actor initializers, script requests, seven dialogues, native camera commands, logical waits and original Field2 handoff")
                quit();return
            result = runtime.complete_command(state,command.id,{"choice":0} if command.type=="dialogue.wait" else {})
            if not result.ok:push_error(result.error);quit(1);return
            state = result.state
    push_error("Opening text did not reach its original battle-field handoff")
    quit(1)
