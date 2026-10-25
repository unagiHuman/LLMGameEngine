from pathlib import Path
import os,runpy
repo=Path(__file__).resolve().parents[2]
os.environ['RICE_FIXED50_ROOT']=os.environ.get('RICE_ALIGNED50_ROOT','/workspace/.cache/llmge-rice-aligned50-20261015')
os.environ['RICE_FIXED50_RAW']=os.environ.get('RICE_ALIGNED50_RAW',str(repo/'artifacts/physics-rice-aligned50-cloud-20261015'))
runpy.run_path(str(repo/'prototypes/physics-rice-fixed50/build.py'),run_name='__main__')
