-- 查找仍由任务使用的共享文件，避免逐个文件扫描整张任务表。
create index transfers_source_file on transfers(source) where source is not null;
create index transfers_artifact_file on transfers(artifact) where artifact is not null;
