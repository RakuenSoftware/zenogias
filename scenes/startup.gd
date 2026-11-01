extends Control
## First-run installation; original event translation happens before gameplay.
var worker: Thread
var choosing_disc := 1
var install_root := "user://xenogears/"

func _ready() -> void:
    $Installer/Disc1/Choose.pressed.connect(_choose.bind(1))
    $Installer/Disc2/Choose.pressed.connect(_choose.bind(2))
    $DiscPicker.file_selected.connect(_selected)
    $Installer/Install.pressed.connect(_begin_install)
    if XenogearsAssets.failure.is_empty():
        $Installer.hide()
        TitleLoop.start()
    else:
        $Message.text = XenogearsAssets.failure

func _choose(disc: int) -> void:
    choosing_disc = disc
    $DiscPicker.title = "Choose Xenogears Disc " + str(disc)
    $DiscPicker.popup_centered_ratio(0.75)

func _selected(path: String) -> void:
    get_node("Installer/Disc" + str(choosing_disc) + "/Path").text = path

func _begin_install() -> void:
    var disc1: String = $Installer/Disc1/Path.text
    var disc2: String = $Installer/Disc2/Path.text
    if not FileAccess.file_exists(disc1) or not FileAccess.file_exists(disc2):
        $Message.text = "Choose both Xenogears disc images."
        return
    $Installer/Install.disabled = true
    $Installer/Disc1/Choose.disabled = true
    $Installer/Disc2/Choose.disabled = true
    $Message.text = "Installing disc content and preparing events. This may take a few minutes…"
    var script_path := ProjectSettings.globalize_path("res://import_assets.py")
    if not FileAccess.file_exists(script_path):
        script_path = OS.get_executable_path().get_base_dir().path_join("import_assets.py")
    worker = Thread.new()
    var error := worker.start(_install.bind(script_path, disc1, disc2, ProjectSettings.globalize_path(install_root)))
    if error != OK:
        worker = null
        $Message.text = "Could not start the installer: " + error_string(error)
        $Installer/Install.disabled = false

func _install(script: String, disc1: String, disc2: String, destination: String) -> Dictionary:
    var output: Array = []
    var executable := "python" if OS.get_name() == "Windows" else "python3"
    var environment := script.get_base_dir().path_join(".venv/Scripts/python.exe" if OS.get_name()=="Windows" else ".venv/bin/python")
    if FileAccess.file_exists(environment):executable = environment
    var code := OS.execute(executable, [script, disc1, "--disc2", disc2, "--output", destination], output, true)
    return {"code": code, "output": "\n".join(output)}

func _process(_delta: float) -> void:
    if worker == null or worker.is_alive():return
    var result: Dictionary = worker.wait_to_finish()
    worker = null
    if int(result.code) != 0:
        $Message.text = "Installation failed.\n" + str(result.output).right(1800)
        $Installer/Install.disabled = false
        $Installer/Disc1/Choose.disabled = false
        $Installer/Disc2/Choose.disabled = false
        return
    XenogearsAssets.root_path = install_root
    XenogearsAssets.reload_assets()
    if not XenogearsAssets.failure.is_empty():
        $Message.text = XenogearsAssets.failure
        $Installer/Install.disabled = false
        return
    $Installer.hide()
    TitleLoop.start()

func _exit_tree() -> void:
    # Installation publishes a complete generation before changing the active manifest.
    if worker != null and worker.is_started():worker.wait_to_finish()
