# Frappe Bench Controller

A WPF application for managing your Frappe bench in both local (Ubuntu) and dockerized environments.

## Features

- **Dual Environment Support**: Switch between Local and Docker modes
- **Bench Commands**: Start, Stop, Restart, Migrate, Clear Cache
- **Real-time Console**: View command output in real-time
- **Dynamic Paths**: Configure paths through settings
- **Clean UI**: Modern interface with color-coded buttons

## Usage

### 1. First Time Setup

Click the **? Settings** button to configure your paths:

#### Local Environment:
- **Bench Path**: Path to your frappe-bench folder (e.g., `~/frappe-bench` or `/home/user/frappe-bench`)

#### Docker Environment:
- **Docker Compose Path**: Path to your docker-compose file (e.g., `.devcontainer-v15/docker-compose.yml`)
- **Docker Container Name**: Name of your container (e.g., `devcontainer-v15-frappe-1`)
- **Bench Path in Container**: Path inside the container (e.g., `frappe-bench`)

### 2. Select Environment

Use the radio buttons at the top to switch between:
- **Local (Ubuntu)**: Runs commands directly on your Ubuntu system
- **Dockerized**: Runs commands inside your Docker container

### 3. Execute Commands

Click any of the command buttons:
- **? Start**: Start the bench
- **? Stop**: Stop the bench
- **?? Restart**: Restart the bench
- **?? Migrate**: Run database migrations
- **?? Clear Cache**: Clear the bench cache
- **? Clear Console**: Clear the console output

### 4. Monitor Output

All command output will be displayed in the console area at the bottom in real-time.

## Default Configuration

### Local:
```bash
cd ~/frappe-bench
bench <command>
```

### Docker:
```bash
sudo docker compose -f .devcontainer-v15/docker-compose.yml up -d
sudo docker exec -e "TERM=xterm-256color" -w /workspace/development -it devcontainer-v15-frappe-1 bash -c "cd frappe-bench && bench <command>"
```

## Notes

- Settings are saved automatically in your AppData folder
- The Docker "Start" command will also start the Docker container if it's not running
- All commands show real-time output in the console
- Paths can be customized in the Settings window

## Requirements

- .NET 10
- Windows (WPF application)
- WSL/Ubuntu (for local mode)
- Docker (for docker mode)
- Sudo access (for docker commands)

## Troubleshooting

If commands fail to execute:
1. Verify your paths in Settings are correct
2. Ensure you have proper permissions (sudo for docker)
3. Check the console output for error messages
4. Make sure your bench is properly set up
"# dev-controller" 
"# dev-controller" 
