# Состояние касс ОФД и размер логов Atol jRpc

Дополнение к уже существующему пакету состояния агента. Новых `MessageType` и hub-методов нет:
`fc` продолжает принимать `AgentStateMessage`. Пока свойств нет в модели `fc`, JSON их просто
отбрасывает — старый сервер из-за этих полей не падает, но и не сохраняет данные.

Сторона агента уже реализована:

| Что | Где |
| --- | --- |
| Пакет | `src/core/Domain/Messages/Dto/AgentStateResponse.cs` |
| Размер логов jRpc | `AgentData.AtolFptrGrpcLogsSize` |
| Состояние касс | `AgentStateResponse.OfdStates`, тип `OfdCashRegisterState` |
| Чтение `OfdState` | `OfdStateFile` → `OfdStateText` |
| Размер каталога jRpc | `AtolFptrGrpcLogsSizeReader` |
| Отправка | hub-метод `AgentStateMessage`, раз в 10 минут (в Debug — раз в минуту) |

`messageType` по-прежнему `0` (`AgentState`). JSON в примерах схематичный: SignalR приводит
имена свойств к camelCase.

## 1. Размер логов Atol jRpc

Поле внутри `agentInformation`, рядом с `driverAto10lLogsSize`. Это отдельный каталог,
в размер логов драйвера ККТ он не входит.

Источник: `%ProgramData%\ATOL\AtolFptrGrpcServer\fptr_logs`, вместе с подкаталогами.
Число — сумма длин файлов в байтах (`long`).

| Ситуация | Значение |
| --- | --- |
| Каталог есть | сумма байт |
| Каталога нет, он пуст или недоступен | `0` |

Отказ доступа агент пишет только в свой лог. Отдельного поля ошибки в пакете нет.
`0` значит и «логов нет», и «прочитать не удалось».

То же поле уходит при регистрации (`RegisterAgent`): там собирается тот же `agentInformation`.
`ofdStates` при регистрации пустой — файл `OfdState` читается только периодическим
`AgentStateMessage`.

```json
{
  "agentToken": "token-agent",
  "messageType": 0,
  "agentInformation": {
    "driverAto10lLogsSize": 1048576,
    "atolFptrGrpcLogsSize": 524288
  }
}
```

В модели данных агента на `fc` добавить `long AtolFptrGrpcLogsSize`.

## 2. Состояние подключённых касс

Поле `ofdStates` на корне пакета `AgentState`, не внутри `agentInformation`.

Источник: `%ProgramData%\ATOL\Frontol6\OfdState`, INI в UTF-16. Секция — номер устройства.
Файл агент не удаляет. Нет файла, не прочитался или в нём нет касс с серийным номером —
`ofdStates: []`, остальной пакет уходит как раньше.

В пакет не попадают:

- секция с пустым или пробельным `SerialNmber`;
- секция, имя которой не целое число.

Даты остаются строками как в файле. `30.12.1899` — пустая дата Frontol, в `DateTime` её
переводить не нужно. Числа из файла (`State`, `FNError`, `DocsCount` и остальные `0/1`) —
`int`, пустое значение становится `0`.

Имена в JSON не повторяют опечатки файла: `SerialNmber` → `serialNumber`, `Addres` → `address`.

```json
{
  "agentToken": "token-agent",
  "messageType": 0,
  "ofdStates": [
    {
      "deviceId": 2160045,
      "fnBufferAge": "30.12.1899",
      "fnExpDate": "05.05.2027",
      "fnExpDateValid": 1,
      "serialNumber": "00109321306860",
      "state": 0,
      "fnError": 0,
      "ofdLastError": 0,
      "networkError": 0,
      "fnErrorText": "",
      "ofdLastErrorText": "",
      "networkErrorText": "",
      "docsCount": 0,
      "needNotify": 0,
      "needFnDurationNotify": 0,
      "messageCaption": "",
      "messageText": "",
      "messageFnDurationCaption": "",
      "messageFnDurationText": "",
      "lastErrorDt": "30.12.1899",
      "messageFnSended": "30.12.1899",
      "userName": "ип жарков а.е.",
      "address": "город",
      "inn": "246104058720",
      "kkmName": "11",
      "kkmModel": "АТОЛ 1Ф"
    }
  ]
}
```

| Поле | Откуда в `OfdState` |
| --- | --- |
| `deviceId` | имя секции, например `[2160045]` |
| `serialNumber` | `SerialNmber` |
| `address` | `Addres` |
| остальные | одноимённый ключ, camelCase |

На `fc` в DTO состояния агента добавить список `OfdStates` с полями из примера.
Новый hub-метод и значение `MessageType` не нужны.

Пока обслуживание Frontol активно, агент `AgentStateMessage` не шлёт вообще.
