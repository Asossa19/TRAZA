-- 21 · Salud y carga de HISTORIAN03 según sus propios tags de sistema (26-11-2026). Solo Live (sin aprobación previa), TOP 50.
--      Investigación: cómo medir la carga de consultas y el estado del Historian. Sin cambios en nada.
SET NOCOUNT ON;
SELECT TOP 50 TagName, DateTime, Value, Quality, QualityDetail
FROM Live
WHERE TagName IN (
  'SysTagHoursQueried', 'SysEventHoursQueried', 'SysHistoryClients', 'SysHistoryCacheFaults', 'SysHistoryCacheUsed',
  'SysPerfCPUTotal', 'SysPerfCPUMax', 'SysPerfRetrievalCPU', 'SysPerfSQLServerCPU', 'SysPerfStorageCPU', 'SysPerfIndexingCPU',
  'SysPerfClientAccessPointCPU', 'SysPerfDiskTime', 'SysPerfMemoryPages', 'SysPerfAvailableMBytes',
  'SysRetrieval', 'SysStorage', 'SysOLEDB', 'SysClientAccessPoint', 'SysStatusMode', 'SysMinutesRun',
  'SysErrErrCnt', 'SysWarnErrCnt', 'SysCritErrCnt', 'SysFatalErrCnt',
  'SysDataAcqOverallItemsPerSec', 'SysStatusRxItemsPerSec', 'SysStatusTopicsRxData', 'SysStatusSFDataPending',
  'SysSpaceMain', 'SysSpacePerm', 'SysSpaceBuffer', 'SysSpaceAlt',
  'SysReplication', 'SysReplicationTotalTags1', 'SysReplicationValuesPerSec1', 'SysReplicationValuesPerSecTotal', 'SysReplicationSyncQueueItemsTotal')
  AND wwTimeZone = 'UTC'
ORDER BY TagName;
