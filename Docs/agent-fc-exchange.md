# Обмен агента и fc

Указатель сообщений SignalR. Поля пакетов здесь не описаны: их смотреть в DTO.
Отдельные контракты: [логи агента](agent-logs-signalr-api.md),
[состояние касс и логи gRpc](agent-state-ofd-and-grpc-logs.md).

Hub: `{CentralServerSettings.Address}/hubs/exchange`.

Имена свойств в JSON — camelCase. `messageType` уходит числом. На `fc` порядок
`MessageType` обязан совпадать с агентом: лишнее или переставленное значение
попадает в обработчик состояния агента.

С версии агента 2.21 `SalesPosition.WareCode`/`GroupCode` и `WareItem.WareCode` —
строки. Агент ниже 2.21 шлёт числа и с `fc` 2.20 несовместим: его `SalesDocuments`
не проходит привязку аргументов, поэтому `fc` выключает ему сбор продаж
(`SalesSyncSettings.LoadSales = false`) до обновления.

Пока идёт обслуживание Frontol, агент не шлёт состояние, логи и запрос версии
и не выполняет входящие команды. Ответа на команду нет, если агент не подключён
или не зарегистрирован — на `fc` нужен таймаут.

У каждого пакета, кроме отмеченных, есть `agentToken` и `messageType`.

## Числа MessageType

| Число | Имя |
| --- | --- |
| 0 | `AgentState` |
| 1 | `NewVersionAsk` |
| 2 | `FrontolLog` |
| 3 | `FrontolSettings` |
| 4 | `FrontolSettingsApplying` |
| 5 | `PaySystemMode` |
| 6 | `DeferredReceipts` |
| 7 | `RestartRemote` |
| 8 | `SalesSyncSettings` |
| 9 | `SalesDocuments` |
| 10 | `SalesCursorRequest` |
| 11 | `SalesDictionary` |
| 12 | `SalesDictionaryApplying` |
| 13 | `LicenseActivation` |
| 14 | `AgentLogs` |
| 15 | `RestartAgent` |
| 16 | `Cashiers` |
| 17 | `CashiersApplying` |

Новое значение добавляется только в конец списка, одновременно на агенте и на `fc`.

## Сообщения

DTO лежат в `src/core/Domain/Messages/Dto/`.

| Hub-метод | Направление | Число | DTO |
| --- | --- | --- | --- |
| `RegisterAgent` | агент → fc | 0 | `AgentStateResponse` — только `agentInformation`, `ofdStates` пустой |
| `AgentRegistered` | fc → агент | — | строка, не пакет `Message` |
| `ReceiveMessage` | fc → агент | — | строка, агент пишет её в лог |
| `AgentStateMessage` | агент → fc | 0 | `AgentStateResponse` |
| `NewVersionRequestMessage` | агент → fc | 1 | `NewVersionRequest` |
| `NewVersionResponse` | fc → агент | 1 | `NewVersionResponse` |
| `FrontolLogMessage` | агент → fc | 2 | `FrontolLogsMessage` |
| `FrontolSettingsRequest` | fc → агент | 3 | `FrontolSettingsRequest` |
| `FrontolSettings` | агент → fc | 3 | `FrontolSettingsResponse` — ответ на запрос настроек |
| `FrontolSettings` | fc → агент | 3 | `FrontolSettingsResponse` — применить настройки |
| `FrontolSettingsApplying` | агент → fc | 4 | `FrontolSettingsApplyingState` |
| `PaySystemMode` | fc → агент | 5 | `PaySystemModeRequest` — ответа нет |
| `DeferredReceiptsRequest` | fc → агент | 6 | `DeferredReceiptsRequest` |
| `DeferredReceipts` | агент → fc | 6 | `DeferredReceiptsResponse` |
| `RestartRemote` | fc → агент | 7 | `RestartRemoteRequest` — ответа нет |
| `SalesSyncSettings` | fc → агент | 8 | `SalesSyncSettingsRequest` — ответа нет |
| `SalesDocuments` | агент → fc | 9 | `SalesDocumentsMessage` |
| `SalesCursorRequest` | агент → fc | 10 | `SalesCursorRequest` |
| `SalesCursor` | fc → агент | 10 | `SalesCursorResponse` |
| `SalesDictionary` | fc → агент | 11 | `SalesDictionaryBatchMessage` |
| `SalesDictionaryApplying` | агент → fc | 12 | `SalesDictionaryApplyingState` |
| `LicenseActivationRequest` | fc → агент | 13 | `LicenseActivationRequest` |
| `LicenseActivation` | агент → fc | 13 | `LicenseActivationResponse` |
| `AgentLogsRequest` | fc → агент | 14 | `AgentLogsRequest` |
| `AgentLogs` | агент → fc | 14 | `AgentLogsResponse` |
| `RestartAgent` | fc → агент | 15 | `RestartAgentRequest` — ответа нет |
| `Cashiers` | fc → агент | 16 | `CashiersBatchMessage` |
| `CashiersApplying` | агент → fc | 17 | `CashiersApplyingState` |

`AgentStateMessage` и `FrontolLogMessage` агент шлёт сам, раз в 10 минут
(в Debug — раз в минуту). `SalesDocuments` и `SalesCursorRequest` — по своему таймеру
сбора продаж. Остальные пакеты агент → fc — ответ на команду из таблицы.
