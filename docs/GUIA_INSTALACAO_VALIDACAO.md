# Guia de Instalação e Validação Física — BladeFlow CNC (v0.6.0)

## 1. Requisitos do Computador da Máquina CNC
- **Sistema Operativo:** Windows 10 ou Windows 11 (`64-bit x64`).
- **Dependência .NET:** Não requer instalação separada de `.NET 8` (o pacote `BladeFlow_v0.5.0` inclui todo o ambiente `self-contained win-x64`).
- **WebView2 Runtime:** Já instalado por omissão no Windows 10/11 actualizado com Microsoft Edge. Se ausente, o script de instalação indica a ligação oficial da Microsoft.
- **Controladora de Movimento:** Placa **Googoltech GTS-PCIe** (`GA1-400-ACC2-R`) com `gts.dll` (`64-bit`) acessível na pasta TPS da máquina, na pasta do executável ou no PATH do sistema.
- **Câmara CCD:** SDK **Hikvision MVS (`64-bit`)** instalado com `MvCameraControl.dll` (habitualmente em `C:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64\MvCameraControl.dll`).

---

## 2. Instalação e Modo Portátil
### Opção A — Instalação Automática no PC da Máquina
1. Extrair `BladeFlow_CNC_v0.6.0_win-x64.zip` para uma pasta temporária.
2. Executar **`Instalar_BladeFlow.bat`** com duplo clique.
3. O instalador copia os ficheiros para `%LOCALAPPDATA%\Programs\BladeFlowCNC`, verifica WebView2 + DLLs (`gts.dll` e `MvCameraControl.dll`) e cria atalhos no Ambiente de Trabalho e no Menu Iniciar (`BladeFlow CNC`).

### Opção B — Execução Portátil Directa
- É possível copiar a pasta `BladeFlow_v0.6.0\` directamente para uma pen USB ou pasta no disco local e abrir `BladeFlow.App.exe` sem instalação.

### Onde são guardadas as definições?
- Todas as preferências do operador (perfil activo, pastas `TPSParameters` importadas, polaridades E-Stop/ACC2, limite de velocidade preferido, fresa Modbus, parâmetros CCD e progresso do Assistente de Validação por perfil) ficam gravadas em:
  `%LOCALAPPDATA%\BladeFlowCNC\settings.json`
- **Invariante de Segurança:** Por segurança industrial, ao arrancar a aplicação o modo **Só Leitura (`MonitorOnly`)** inicia **sempre activo**, mesmo quando outras preferências são restauradas.

---

## 3. Protocolo Progressivo de Validação Física (8 Passos)
Abra **`Validação (0/8)`** na barra superior do **BladeFlow CNC** e execute **por ordem** para **TPS X9 2516** e **TPS S2**:

1. **Ambiente 64-bit e DLLs (GTS & Hikvision):** Confirmar que `gts.dll` e `MvCameraControl.dll` surgem como detectadas.
2. **Ligação à Placa GTS em Só Leitura:** Seleccionar `Máquina Real` mantendo `Só Leitura` activo. Confirmar leitura contínua de coordenadas sem energizar os servos.
3. **Teste Físico de E-Stop e Anticolisão:** Premir o botão E-Stop físico e accionar a barra anticolisão. Verificar mudança de bits em `DI 1..16` e ajustar `E-Stop Active-Low (NC)` se necessário.
4. **Verificação de Saídas I/O (Vácuo e Relés):** Com servos desligados, testar bomba de vácuo, zonas e relés confirmando a polaridade `Saídas ACC2 Active-Low`.
5. **Activação de Servos e Jog Curto a 10%:** Definir velocidade máxima a `10%`, desactivar `Só Leitura`, ligar servos e fazer deslocamentos de `1 mm` a `10 mm` nos eixos X, Y e Z com a mão junto ao E-Stop físico.
6. **Homing Seguro (Z Primeiro) e Sensor AKI:** Executar Homing completo confirmando que o eixo Z recolhe antes de X/Y, e validar a sonda de altura `AKI`.
7. **Execução de Teste em Corte no Ar:** Activar `Corte no Ar` (Z +10 mm e fresa desligada), carregar um ficheiro simples e validar o percurso Look-Ahead e a orientação tangencial.
8. **Câmara CCD Hikvision e Alinhamento de 4 Marcas:** Ligar a câmara real na janela CCD, ajustar exposição/ganho/limiar sobre marcas impressas e confirmar erro residual `<= 0.50 mm` e os desvios `OffsetToLightX/Y` antes do primeiro corte real.

---

## 4. Exportação de Diagnóstico
No interior da janela **Validação**, clique em **`Exportar Diagnóstico (.md)`** para guardar um relatório completo em Markdown (`.md`) acompanhado dos dados estruturados em JSON (`.json`), contendo:
- Versão da aplicação, arquitectura e perfil TPS activo;
- Caminhos detectados de `gts.dll` e `MvCameraControl.dll`;
- Posições actuais, polaridades de segurança, máscaras hexadecimais `DI/DO/Limites` e registo de eventos recentes;
- Tabela completa dos 8 passos com notas do operador.

---

## 5. Actualizações Automáticas via GitHub (Popup na Aplicação)
- Sempre que abre o **BladeFlow CNC**, a aplicação consulta silenciosamente em segundo plano o último lançamento publicado em `https://github.com/Xlhoube/BladeFlow-CNC/releases/latest`.
- Se o PC da máquina estiver sem internet, a verificação termina sem erros e não bloqueia o arranque nem o trabalho da CNC.
- Quando existir uma versão mais recente, aparece um **popup automático** com as novidades da versão e três opções:
  1. **Actualizar Agora:** transfere o pacote `.zip`, valida a integridade do arquivo, fecha a aplicação em segurança, substitui os ficheiros mantendo intactas as definições e as DLLs locais (`gts.dll` / `MvCameraControl.dll`) e reabre automaticamente a nova versão.
  2. **Mais Tarde:** fecha o aviso para esta sessão (pode voltar a verificar no botão **`Actualizar`** da barra superior).
  3. **Ignorar esta versão:** memoriza em `settings.json` para não voltar a abrir o popup para essa versão específica.
- **Intertravamento de Segurança:** A actualização automática é bloqueada se a máquina estiver em `Running`, `Homing` ou `Paused`.
- **Para publicar futuras versões:** actualize a versão nos projectos, faça commit das alterações e execute no terminal da raiz do projecto:
  `.\publish-release.ps1 -Version 0.7.0 -Notes "Descrição das novidades"`
